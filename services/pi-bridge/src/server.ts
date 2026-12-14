import { execFile } from "node:child_process";
import { createHash, randomUUID, timingSafeEqual } from "node:crypto";
import { existsSync } from "node:fs";
import { readFile } from "node:fs/promises";
import http from "node:http";
import { homedir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import { promisify } from "node:util";

import { PiRpcClient, type PiRunResult } from "./pi-rpc-client.js";

const execFileAsync = promisify(execFile);

const MAX_BODY_BYTES = 1_048_576;
const MODELS_CACHE_MS = 30_000;
const DEFAULT_MAX_TURNS = 40;
const DEFAULT_TIMEOUT_SECONDS = 900;

export interface PiBridgeConfig {
  host: string;
  port: number;
  authToken: string;
  piBinaryPath: string;
  piAgentDir: string;
  mcpUrl: string;
  mcpApiKey: string;
}

export interface AgentRunRequest {
  runId?: string;
  engagementId?: string;
  modelId?: string;
  thinkingMode?: string;
  systemPrompt: string;
  prompt: string;
  maxTurns?: number;
  timeoutSeconds?: number;
}

export interface CompletionRequest {
  modelId?: string;
  thinkingMode?: string;
  systemPrompt?: string;
  prompt: string;
  timeoutSeconds?: number;
}

interface ActiveRun {
  client: PiRpcClient;
  abort: () => void;
}

interface ModelsCache {
  expiresAt: number;
  payload: Record<string, unknown>;
}

export function loadConfig(env: NodeJS.ProcessEnv = process.env): PiBridgeConfig {
  const port = Number.parseInt(env["PORT"] ?? "8090", 10);
  return {
    host: env["HOST"] ?? "127.0.0.1",
    port: Number.isFinite(port) ? port : 8090,
    authToken: env["PI_BRIDGE_AUTH_TOKEN"] ?? "",
    piBinaryPath: env["PI_BINARY_PATH"] ?? "pi",
    piAgentDir: env["PI_CODING_AGENT_DIR"] ?? join(homedir(), ".pi", "agent"),
    mcpUrl: env["TREX_MCP_URL"] ?? "",
    mcpApiKey: env["TREX_MCP_API_KEY"] ?? "",
  };
}

function trexMcpExtensionPath(): string {
  return fileURLToPath(new URL("./extensions/trex-mcp.js", import.meta.url));
}

function bearerMatches(expected: string, provided: string | undefined): boolean {
  if (expected.length === 0) {
    return true;
  }

  if (!provided) {
    return false;
  }

  const expectedHash = createHash("sha256").update(expected).digest();
  const providedHash = createHash("sha256").update(provided).digest();
  return timingSafeEqual(expectedHash, providedHash);
}

async function readPiAuthFile(agentDir: string): Promise<Record<string, unknown> | undefined> {
  const path = join(agentDir, "auth.json");
  if (!existsSync(path)) {
    return undefined;
  }

  try {
    const parsed: unknown = JSON.parse(await readFile(path, "utf8"));
    return parsed && typeof parsed === "object" ? (parsed as Record<string, unknown>) : undefined;
  } catch {
    return undefined;
  }
}

async function probePiVersion(binaryPath: string): Promise<string | undefined> {
  try {
    const { stdout } = await execFileAsync(binaryPath, ["--version"], { timeout: 5_000 });
    return stdout.trim().slice(0, 120) || undefined;
  } catch {
    return undefined;
  }
}

function toAgentRunResult(result: PiRunResult): Record<string, unknown> {
  return {
    status: result.status,
    summaryText: result.summaryText,
    toolCallsExecuted: result.toolCallsExecuted,
    usage: {
      inputTokens: result.usage.inputTokens,
      outputTokens: result.usage.outputTokens,
      totalTokens: result.usage.totalTokens,
    },
    trace: result.toolOutcomes,
    ...(result.error ? { diagnostic: result.error } : {}),
  };
}

async function readJsonBody(request: http.IncomingMessage): Promise<unknown> {
  return new Promise((resolve, reject) => {
    const chunks: Buffer[] = [];
    let total = 0;
    request.on("data", (chunk: Buffer) => {
      total += chunk.length;
      if (total > MAX_BODY_BYTES) {
        reject(new Error("Request body too large."));
        request.destroy();
        return;
      }

      chunks.push(chunk);
    });
    request.on("end", () => {
      try {
        const raw = Buffer.concat(chunks).toString("utf8");
        resolve(raw.length === 0 ? {} : JSON.parse(raw));
      } catch {
        reject(new Error("Request body must be valid JSON."));
      }
    });
    request.on("error", reject);
  });
}

function sendJson(response: http.ServerResponse, status: number, body: unknown): void {
  const payload = JSON.stringify(body);
  response.writeHead(status, {
    "content-type": "application/json; charset=utf-8",
    "content-length": Buffer.byteLength(payload),
    "cache-control": "no-store",
  });
  response.end(payload);
}

/**
 * Creates the pi-bridge HTTP server. The server never embeds a Pi process itself:
 * every run spawns an isolated `pi --mode rpc --no-session --no-tools` child.
 */
export function createPiBridgeServer(config: PiBridgeConfig): http.Server {
  const activeRuns = new Map<string, ActiveRun>();
  let modelsCache: ModelsCache | undefined;

  const isAuthorized = (request: http.IncomingMessage): boolean => {
    if (config.authToken.length === 0) {
      return true;
    }

    const header = request.headers.authorization;
    const provided = header?.startsWith("Bearer ") ? header.slice("Bearer ".length) : undefined;
    return bearerMatches(config.authToken, provided);
  };

  const readModels = async (): Promise<Record<string, unknown>> => {
    if (modelsCache && modelsCache.expiresAt > Date.now()) {
      return modelsCache.payload;
    }

    const auth = await readPiAuthFile(config.piAgentDir);
    const authenticatedProviders = auth ? Object.keys(auth).sort() : [];
    const client = new PiRpcClient({
      binaryPath: config.piBinaryPath,
      timeoutSeconds: 30,
    });
    try {
      const data = (await client.getAvailableModels()) as
        | { models?: Array<Record<string, unknown>> }
        | undefined;
      const models = (Array.isArray(data?.models) ? data.models : []).map((model) => {
        const provider = String(model["provider"] ?? "unknown");
        return {
          provider,
          modelId: String(model["id"] ?? model["modelId"] ?? "unknown"),
          displayName: String(model["name"] ?? model["displayName"] ?? model["id"] ?? "unknown"),
          authenticated: authenticatedProviders.some(
            (name) => name === provider || provider.startsWith(name),
          ),
        };
      });
      const payload = { models };
      modelsCache = { expiresAt: Date.now() + MODELS_CACHE_MS, payload };
      return payload;
    } catch {
      const payload = {
        models: [],
        diagnostic: "Pi or its authenticated session is unavailable.",
      };
      modelsCache = { expiresAt: Date.now() + MODELS_CACHE_MS, payload };
      return payload;
    } finally {
      await client.dispose();
    }
  };

  const runAgent = async (
    body: AgentRunRequest,
    runId: string,
    controller: AbortController,
  ): Promise<Record<string, unknown>> => {
    const client = new PiRpcClient({
      binaryPath: config.piBinaryPath,
      model: body.modelId,
      thinking: body.thinkingMode,
      extensionPath: trexMcpExtensionPath(),
      appendSystemPrompt: body.systemPrompt,
      timeoutSeconds: body.timeoutSeconds ?? DEFAULT_TIMEOUT_SECONDS,
      maxTurns: body.maxTurns ?? DEFAULT_MAX_TURNS,
      env: {
        TREX_MCP_URL: config.mcpUrl,
        TREX_MCP_API_KEY: config.mcpApiKey,
        ...(body.engagementId ? { TREX_ENGAGEMENT_ID: body.engagementId } : {}),
      },
    });
    activeRuns.set(runId, { client, abort: () => controller.abort() });
    try {
      const result = await client.prompt(body.prompt, { signal: controller.signal });
      return toAgentRunResult(result);
    } finally {
      activeRuns.delete(runId);
      await client.dispose();
    }
  };

  const runCompletion = async (body: CompletionRequest): Promise<Record<string, unknown>> => {
    const client = new PiRpcClient({
      binaryPath: config.piBinaryPath,
      model: body.modelId,
      thinking: body.thinkingMode,
      appendSystemPrompt: body.systemPrompt,
      timeoutSeconds: body.timeoutSeconds ?? 120,
      maxTurns: 1,
    });
    try {
      const result = await client.prompt(body.prompt);
      return {
        text: result.summaryText,
        usage: {
          inputTokens: result.usage.inputTokens,
          outputTokens: result.usage.outputTokens,
          totalTokens: result.usage.totalTokens,
        },
        status: result.status,
      };
    } finally {
      await client.dispose();
    }
  };

  return http.createServer((request, response) => {
    void (async () => {
      const url = new URL(request.url ?? "/", "http://localhost");
      const path = url.pathname;

      if (request.method === "GET" && path === "/health") {
        const auth = await readPiAuthFile(config.piAgentDir);
        const version = await probePiVersion(config.piBinaryPath);
        sendJson(response, 200, {
          ok: true,
          piAvailable: version !== undefined,
          piVersion: version ?? null,
          authFilePresent: auth !== undefined,
          authenticatedProviders: auth ? Object.keys(auth).sort() : [],
        });
        return;
      }

      if (!path.startsWith("/v1/")) {
        sendJson(response, 404, { error: "Not found." });
        return;
      }

      if (!isAuthorized(request)) {
        response.setHeader("www-authenticate", "Bearer");
        sendJson(response, 401, { error: "Unauthorized." });
        return;
      }

      if (request.method === "GET" && path === "/v1/models") {
        sendJson(response, 200, await readModels());
        return;
      }

      if (request.method === "POST" && path === "/v1/agent-runs") {
        const body = (await readJsonBody(request)) as AgentRunRequest;
        if (typeof body.prompt !== "string" || body.prompt.length === 0) {
          sendJson(response, 400, { error: "prompt is required." });
          return;
        }

        const runId = typeof body.runId === "string" && body.runId.length > 0 ? body.runId : randomUUID();
        const controller = new AbortController();
        const result = await runAgent(body, runId, controller);
        sendJson(response, 200, { runId, ...result });
        return;
      }

      const abortMatch = /^\/v1\/agent-runs\/([^/]+)\/abort$/.exec(path);
      if (request.method === "POST" && abortMatch) {
        const runId = decodeURIComponent(abortMatch[1] ?? "");
        const run = activeRuns.get(runId);
        if (!run) {
          sendJson(response, 404, { error: "Run not found." });
          return;
        }

        run.abort();
        sendJson(response, 200, { runId, status: "AbortRequested" });
        return;
      }

      if (request.method === "POST" && path === "/v1/completions") {
        const body = (await readJsonBody(request)) as CompletionRequest;
        if (typeof body.prompt !== "string" || body.prompt.length === 0) {
          sendJson(response, 400, { error: "prompt is required." });
          return;
        }

        sendJson(response, 200, await runCompletion(body));
        return;
      }

      sendJson(response, 404, { error: "Not found." });
    })().catch((error: unknown) => {
      const message = error instanceof Error ? error.message : "Internal error.";
      if (!response.headersSent) {
        sendJson(response, 400, { error: message });
      } else {
        response.end();
      }
    });
  });
}

const isEntrypoint =
  process.argv[1] !== undefined && import.meta.url === new URL(`file://${process.argv[1]}`).href;

if (isEntrypoint) {
  const config = loadConfig();
  const server = createPiBridgeServer(config);
  server.listen(config.port, config.host, () => {
    // Deliberately does not print tokens, agent dir contents, or MCP secrets.
    process.stdout.write(`pi-bridge listening on http://${config.host}:${config.port}\n`);
  });
}
