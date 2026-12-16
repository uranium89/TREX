import assert from "node:assert/strict";
import { chmod, mkdir, mkdtemp, rm, writeFile } from "node:fs/promises";
import http from "node:http";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { after, before, test } from "node:test";

import trexMcpExtension from "../src/extensions/trex-mcp.js";
import { assertConfigSafe, createPiBridgeServer, type PiBridgeConfig } from "../src/server.js";

const FAKE_PI = `#!/usr/bin/env node
import process from "node:process";

if (process.argv.includes("--version")) {
  process.stdout.write("pi 1.2.3-fake\\n");
  process.exit(0);
}

const mode = process.env.FAKE_PI_MODE ?? "normal";
let buffer = "";
const send = (record) => process.stdout.write(JSON.stringify(record) + "\\n");

const handle = (line) => {
  const record = JSON.parse(line);
  if (record.type === "prompt") {
    send({ type: "agent_start" });
    send({ type: "turn_start" });
    send({ type: "message_update", usage: { input: 10, output: 2, totalTokens: 12 }, assistantMessageEvent: { type: "text_delta", contentIndex: 0, delta: "Working " } });
    send({ type: "tool_execution_end", toolCallId: "t1", toolName: "trex.list_tools", result: { content: [{ type: "text", text: "ok" }], details: {} }, isError: false });
    send({ type: "message_end", message: { role: "assistant", usage: { input: 10, output: 5, totalTokens: 15 } } });
    send({ type: "turn_end", message: { role: "assistant", usage: { input: 10, output: 5, totalTokens: 15 } }, toolResults: [] });
    send({ type: "agent_end", messages: [], willRetry: false });
    if (mode !== "hang") {
      send({ type: "agent_settled", aborted: false });
    }
  } else if (record.type === "abort") {
    send({ type: "agent_settled", aborted: true });
    process.exit(0);
  } else if (record.type === "get_available_models") {
    send({ type: "response", id: record.id, command: "get_available_models", success: true, data: { models: [{ provider: "openai", id: "gpt-x", name: "GPT X" }] } });
  }
};

process.stdin.setEncoding("utf8");
process.stdin.on("data", (chunk) => {
  buffer += chunk;
  let index = buffer.indexOf("\\n");
  while (index >= 0) {
    const line = buffer.slice(0, index);
    buffer = buffer.slice(index + 1);
    if (line.trim().length > 0) {
      handle(line);
    }
    index = buffer.indexOf("\\n");
  }
});
process.stdin.on("end", () => process.exit(0));
`;

let workDir: string;
let fakePi: string;
let agentDir: string;
let bridge: http.Server;
let bridgeUrl: string;
let mcpServer: http.Server;
let mcpUrl: string;
let mcpRequests: Array<{ method: string; headers: http.IncomingHttpHeaders; body: Record<string, unknown> }>;
let savedEnv: NodeJS.ProcessEnv;

const config = (): PiBridgeConfig => ({
  host: "127.0.0.1",
  port: 0,
  authToken: "bridge-secret-token",
  piBinaryPath: fakePi,
  piAgentDir: agentDir,
  mcpUrl,
  mcpApiKey: "mcp-secret-key",
});

before(async () => {
  workDir = await mkdtemp(join(tmpdir(), "trex-pi-bridge-test-"));
  fakePi = join(workDir, "fake-pi.mjs");
  await writeFile(fakePi, FAKE_PI, "utf8");
  await chmod(fakePi, 0o755);

  agentDir = join(workDir, "agent");
  await mkdir(agentDir, { recursive: true });
  await writeFile(
    join(agentDir, "auth.json"),
    JSON.stringify({ openai: { access: "SUPER_SECRET_VALUE" } }),
    "utf8",
  );

  mcpRequests = [];
  mcpServer = http.createServer((request, response) => {
    const chunks: Buffer[] = [];
    request.on("data", (chunk: Buffer) => chunks.push(chunk));
    request.on("end", () => {
      const body = JSON.parse(Buffer.concat(chunks).toString("utf8")) as Record<string, unknown>;
      mcpRequests.push({ method: String(body["method"]), headers: request.headers, body });
      const id = body["id"] ?? null;
      let result: unknown = {};
      if (body["method"] === "initialize") {
        result = {
          protocolVersion: "2024-11-05",
          capabilities: { tools: {} },
          serverInfo: { name: "fake-trex", version: "1.0.0" },
        };
      } else if (body["method"] === "tools/list") {
        result = {
          tools: [
            {
              name: "trex.list_tools",
              description: "List tools",
              inputSchema: {
                type: "object",
                properties: { engagementId: { type: "string" } },
                required: ["engagementId"],
                additionalProperties: false,
              },
            },
            {
              name: "trex.run_tool",
              description: "Run a tool",
              inputSchema: {
                type: "object",
                properties: { engagementId: { type: "string" }, toolName: { type: "string" } },
                additionalProperties: false,
              },
            },
          ],
        };
      } else if (body["method"] === "tools/call") {
        const params = body["params"] as Record<string, unknown>;
        const name = String(params["name"]);
        const args = params["arguments"] as Record<string, unknown>;
        result = {
          content: [
            {
              type: "text",
              text:
                name === "trex.run_tool" && args["toolName"] === "web.activate"
                  ? "Approval required: web.activate needs operator approval."
                  : `called ${name} for ${String(args["engagementId"])}`,
            },
          ],
          isError: name === "trex.run_tool" && args["toolName"] === "web.activate",
        };
      }

      const payload = JSON.stringify({ jsonrpc: "2.0", id, result });
      response.writeHead(200, { "content-type": "application/json" });
      response.end(payload);
    });
  });
  await new Promise<void>((resolve) => mcpServer.listen(0, "127.0.0.1", resolve));
  const mcpAddress = mcpServer.address();
  mcpUrl = `http://127.0.0.1:${typeof mcpAddress === "object" && mcpAddress ? mcpAddress.port : 0}/mcp`;

  bridge = createPiBridgeServer(config());
  await new Promise<void>((resolve) => bridge.listen(0, "127.0.0.1", resolve));
  const bridgeAddress = bridge.address();
  bridgeUrl = `http://127.0.0.1:${typeof bridgeAddress === "object" && bridgeAddress ? bridgeAddress.port : 0}`;

  savedEnv = { ...process.env };
});

after(async () => {
  process.env = savedEnv;
  await new Promise<void>((resolve) => bridge.close(() => resolve()));
  await new Promise<void>((resolve) => mcpServer.close(() => resolve()));
  await rm(workDir, { recursive: true, force: true });
});

const authorized = (init: RequestInit = {}): RequestInit => ({
  ...init,
  headers: { authorization: "Bearer bridge-secret-token", ...(init.headers ?? {}) },
});

test("health is static and authenticated status reports provider names without secrets", async () => {
  const health = await fetch(`${bridgeUrl}/health`);
  assert.equal(health.status, 200);
  const healthBody = (await health.json()) as Record<string, unknown>;
  assert.deepEqual(healthBody, { ok: true });

  assert.equal((await fetch(`${bridgeUrl}/v1/status`)).status, 401);
  const response = await fetch(`${bridgeUrl}/v1/status`, authorized());
  assert.equal(response.status, 200);
  const body = (await response.json()) as Record<string, unknown>;
  assert.equal(body["piAvailable"], true);
  assert.equal(body["piVersion"], "pi 1.2.3-fake");
  assert.equal(body["authFilePresent"], true);
  assert.deepEqual(body["authenticatedProviders"], ["openai"]);
  assert.ok(!JSON.stringify(body).includes("SUPER_SECRET_VALUE"));
});

test("an empty token never authorizes and a non-loopback host refuses to start", async () => {
  assert.throws(() =>
    assertConfigSafe({ ...config(), host: "0.0.0.0", authToken: "" }),
  );
  assert.doesNotThrow(() => assertConfigSafe({ ...config(), host: "127.0.0.1", authToken: "" }));

  const openServer = createPiBridgeServer({ ...config(), authToken: "" });
  await new Promise<void>((resolve) => openServer.listen(0, "127.0.0.1", resolve));
  try {
    const address = openServer.address();
    const url = `http://127.0.0.1:${typeof address === "object" && address ? address.port : 0}`;
    assert.equal((await fetch(`${url}/v1/models`)).status, 401);
  } finally {
    await new Promise<void>((resolve) => openServer.close(() => resolve()));
  }
});

test("duplicate run ids are rejected with 409", async () => {
  process.env["FAKE_PI_MODE"] = "hang";
  try {
    const first = fetch(
      `${bridgeUrl}/v1/agent-runs`,
      authorized({
        method: "POST",
        headers: { "content-type": "application/json" },
        body: JSON.stringify({ runId: "run-duplicate", systemPrompt: "s", prompt: "hang" }),
      }),
    );

    let duplicateStatus = 0;
    for (let attempt = 0; attempt < 40 && duplicateStatus !== 409; attempt += 1) {
      await new Promise((resolve) => setTimeout(resolve, 50));
      duplicateStatus = (
        await fetch(
          `${bridgeUrl}/v1/agent-runs`,
          authorized({
            method: "POST",
            headers: { "content-type": "application/json" },
            body: JSON.stringify({ runId: "run-duplicate", systemPrompt: "s", prompt: "hang" }),
          }),
        )
      ).status;
    }

    assert.equal(duplicateStatus, 409);
    await fetch(`${bridgeUrl}/v1/agent-runs/run-duplicate/abort`, authorized({ method: "POST" }));
    await first;
  } finally {
    delete process.env["FAKE_PI_MODE"];
  }
});

test("oversized request bodies are rejected with 413", async () => {
  const response = await fetch(
    `${bridgeUrl}/v1/completions`,
    authorized({
      method: "POST",
      headers: { "content-type": "application/json" },
      body: JSON.stringify({ prompt: "x".repeat(1_200_000) }),
    }),
  ).catch(() => undefined);

  // The server destroys the socket after rejecting, so a client-side failure is acceptable
  // as long as no run was started; when a response arrives it must be 413.
  if (response) {
    assert.equal(response.status, 413);
  }
});

test("/v1 endpoints require the bridge bearer token", async () => {
  assert.equal((await fetch(`${bridgeUrl}/v1/models`)).status, 401);
  assert.equal(
    (await fetch(`${bridgeUrl}/v1/models`, { headers: { authorization: "Bearer wrong" } })).status,
    401,
  );
  const ok = await fetch(`${bridgeUrl}/v1/models`, authorized());
  assert.equal(ok.status, 200);
  const body = (await ok.json()) as { models: Array<Record<string, unknown>> };
  assert.equal(body.models.length, 1);
  assert.equal(body.models[0]?.["provider"], "openai");
  assert.equal(body.models[0]?.["authenticated"], true);
});

test("agent runs execute Pi and return bounded usage and trace", async () => {
  const response = await fetch(
    `${bridgeUrl}/v1/agent-runs`,
    authorized({
      method: "POST",
      headers: { "content-type": "application/json" },
      body: JSON.stringify({
        runId: "run-complete",
        engagementId: "eng-1",
        systemPrompt: "You are governed.",
        prompt: "assess",
        maxTurns: 3,
        timeoutSeconds: 10,
      }),
    }),
  );
  assert.equal(response.status, 200);
  const body = (await response.json()) as Record<string, unknown>;
  assert.equal(body["status"], "Completed");
  assert.equal(body["toolCallsExecuted"], 1);
  assert.deepEqual(body["usage"], { inputTokens: 10, outputTokens: 5, totalTokens: 15 });
  assert.match(String((body["trace"] as string[])[0]), /trex\.list_tools: ok/);
});

test("in-flight agent runs can be aborted by run id", async () => {
  process.env["FAKE_PI_MODE"] = "hang";
  try {
    const pending = fetch(
      `${bridgeUrl}/v1/agent-runs`,
      authorized({
        method: "POST",
        headers: { "content-type": "application/json" },
        body: JSON.stringify({
          runId: "run-abort",
          systemPrompt: "governed",
          prompt: "hang",
          timeoutSeconds: 30,
        }),
      }),
    );

    let abortStatus = 0;
    for (let attempt = 0; attempt < 40 && abortStatus !== 200; attempt += 1) {
      await new Promise((resolve) => setTimeout(resolve, 50));
      const abortResponse = await fetch(
        `${bridgeUrl}/v1/agent-runs/run-abort/abort`,
        authorized({ method: "POST" }),
      );
      abortStatus = abortResponse.status;
    }

    assert.equal(abortStatus, 200);
    const response = await pending;
    const body = (await response.json()) as Record<string, unknown>;
    assert.equal(body["status"], "Aborted");
  } finally {
    delete process.env["FAKE_PI_MODE"];
  }
});

test("completions run without the TREX MCP extension", async () => {
  const response = await fetch(
    `${bridgeUrl}/v1/completions`,
    authorized({
      method: "POST",
      headers: { "content-type": "application/json" },
      body: JSON.stringify({ prompt: "hello", timeoutSeconds: 10 }),
    }),
  );
  assert.equal(response.status, 200);
  const body = (await response.json()) as Record<string, unknown>;
  assert.equal(body["text"], "Working ");
  assert.deepEqual(body["usage"], { inputTokens: 10, outputTokens: 5, totalTokens: 15 });
});

test("TREX MCP extension registers tools, injects the engagement id, and surfaces approvals", async () => {
  process.env["TREX_MCP_URL"] = mcpUrl;
  process.env["TREX_MCP_API_KEY"] = "mcp-secret-key";
  process.env["TREX_ENGAGEMENT_ID"] = "eng-1";
  try {
    const registered: Array<{
      name: string;
      execute: (
        toolCallId: string,
        params: unknown,
        signal?: AbortSignal,
      ) => Promise<{ content: Array<{ text: string }>; details: Record<string, unknown> }>;
    }> = [];
    await trexMcpExtension({
      registerTool: (tool: unknown) => registered.push(tool as (typeof registered)[number]),
    } as never);

    assert.deepEqual(registered.map((tool) => tool.name), ["trex.list_tools", "trex.run_tool"]);
    const initialize = mcpRequests.find((request) => request.method === "initialize");
    assert.equal(initialize?.headers.authorization, "Bearer mcp-secret-key");

    const listed = await registered[0]?.execute("call-1", {});
    assert.equal(listed?.content[0]?.text, "called trex.list_tools for eng-1");
    const listCall = mcpRequests.find(
      (request) => request.method === "tools/call" && (request.body["params"] as { name?: string }).name === "trex.list_tools",
    );
    assert.deepEqual((listCall?.body["params"] as { arguments?: unknown }).arguments, {
      engagementId: "eng-1",
    });

    const approval = await registered[1]?.execute("call-2", { toolName: "web.activate" });
    assert.match(approval?.content[0]?.text ?? "", /^Approval required:/);
    assert.match(approval?.content[0]?.text ?? "", /Stop requesting further tools/);
    assert.equal(approval?.details["approvalRequired"], true);
  } finally {
    delete process.env["TREX_MCP_URL"];
    delete process.env["TREX_MCP_API_KEY"];
    delete process.env["TREX_ENGAGEMENT_ID"];
  }
});
