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
const VERSION_CACHE_MS = 60_000;
const DEFAULT_MAX_TURNS = 40;
const DEFAULT_TIMEOUT_SECONDS = 900;
const MAX_MAX_TURNS = 100;
const MAX_TIMEOUT_SECONDS = 3_600;
const MAX_CONCURRENT_RUNS = 4;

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
  // An empty expected token never matches: the bridge is fail-closed even on loopback.
  if (expected.length === 0 || !provided) {
    return false;
  }

  const expectedHash = createHash("sha256").update(expected).digest();
  const providedHash = createHash("sha256").update(provided).digest();
  return timingSafeEqual(expectedHash, providedHash);
}

/**
 * Refuses to start when the bridge would listen on a non-loopback address without a
 * bearer token, because anyone who can reach it could drive the operator's Pi account.
 */
export function assertConfigSafe(config: PiBridgeConfig): void {
  if (config.authToken.length > 0) {
    return;
  }

  if (isLoopbackHost(config.host)) {
    return;
  }

  throw new Error(
    `PI_BRIDGE_AUTH_TOKEN is required when HOST (${config.host}) is not loopback.`,
  );
}

function isLoopbackHost(host: string): boolean {
  return host === "127.0.0.1" || host === "::1" || host === "localhost";
}

function clamp(value: number | undefined, fallback: number, min: number, max: number): number {
  const candidate = typeof value === "number" && Number.isFinite(value) ? value : fallback;
  return Math.min(max, Math.max(min, Math.trunc(candidate)));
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
        reject(new RequestError(413, "Request body too large."));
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
        reject(new RequestError(400, "Request body must be valid JSON."));
      }
    });
    request.on("error", reject);
  });
}

class RequestError extends Error {
  constructor(
    readonly status: number,
    message: string,
  ) {
    super(message);
  }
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
    const header = request.headers.authorization;
    const provided = header?.startsWith("Bearer ") ? header.slice("Bearer ".length) : undefined;
    return bearerMatches(config.authToken, provided);
  };

  let versionCache: { expiresAt: number; value: string | undefined } | undefined;
  const readPiVersion = async (): Promise<string | undefined> => {
    if (versionCache && versionCache.expiresAt > Date.now()) {
      return versionCache.value;
    }

    const value = await probePiVersion(config.piBinaryPath);
    versionCache = { expiresAt: Date.now() + VERSION_CACHE_MS, value };
    return value;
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
      timeoutSeconds: clamp(body.timeoutSeconds, DEFAULT_TIMEOUT_SECONDS, 1, MAX_TIMEOUT_SECONDS),
      maxTurns: clamp(body.maxTurns, DEFAULT_MAX_TURNS, 1, MAX_MAX_TURNS),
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

  const runCompletion = async (
    body: CompletionRequest,
    controller: AbortController,
  ): Promise<Record<string, unknown>> => {
    const client = new PiRpcClient({
      binaryPath: config.piBinaryPath,
      model: body.modelId,
      thinking: body.thinkingMode,
      appendSystemPrompt: body.systemPrompt,
      timeoutSeconds: clamp(body.timeoutSeconds, 120, 1, MAX_TIMEOUT_SECONDS),
      maxTurns: 1,
    });
    try {
      const result = await client.prompt(body.prompt, { signal: controller.signal });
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
        // Static liveness only: no auth details, no provider names, no child process.
        sendJson(response, 200, { ok: true });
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

      if (request.method === "GET" && path === "/v1/status") {
        const auth = await readPiAuthFile(config.piAgentDir);
        const version = await readPiVersion();
        sendJson(response, 200, {
          ok: true,
          piAvailable: version !== undefined,
          piVersion: version ?? null,
          authFilePresent: auth !== undefined,
          authenticatedProviders: auth ? Object.keys(auth).sort() : [],
        });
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

        if (activeRuns.size >= MAX_CONCURRENT_RUNS) {
          sendJson(response, 429, { error: "Too many concurrent runs." });
          return;
        }

        const runId =
          typeof body.runId === "string" && body.runId.length > 0 ? body.runId : randomUUID();
        if (activeRuns.has(runId)) {
          sendJson(response, 409, { error: "runId is already in use." });
          return;
        }

        const controller = new AbortController();
        response.on("close", () => {
          if (!response.writableEnded) {
            controller.abort();
          }
        });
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

        const controller = new AbortController();
        response.on("close", () => {
          if (!response.writableEnded) {
            controller.abort();
          }
        });
        sendJson(response, 200, await runCompletion(body, controller));
        return;
      }

      sendJson(response, 404, { error: "Not found." });
    })().catch((error: unknown) => {
      const status = error instanceof RequestError ? error.status : 500;
      const message =
        error instanceof RequestError ? error.message : "The bridge could not complete the request.";
      if (!response.headersSent) {
        sendJson(response, status, { error: message });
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
  assertConfigSafe(config);
  const server = createPiBridgeServer(config);
  server.listen(config.port, config.host, () => {
    // Deliberately does not print tokens, agent dir contents, or MCP secrets.
    process.stdout.write(`pi-bridge listening on http://${config.host}:${config.port}\n`);
  });
}
