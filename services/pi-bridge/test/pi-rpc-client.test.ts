import assert from "node:assert/strict";
import { chmod, mkdtemp, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { after, before, test } from "node:test";

import { buildPiArgs, PiRpcClient } from "../src/pi-rpc-client.js";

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
    send({ type: "tool_execution_start", toolCallId: "t1", toolName: "trex.list_tools", args: {} });
    send({ type: "tool_execution_end", toolCallId: "t1", toolName: "trex.list_tools", result: { content: [{ type: "text", text: mode === "approval" ? "Approval required: web.activate needs approval." : "ok" }], details: {} }, isError: mode === "approval" });
    send({ type: "message_end", message: { role: "assistant", usage: { input: 10, output: 5, totalTokens: 15 } } });
    send({ type: "turn_end", message: { role: "assistant", usage: { input: 10, output: 5, totalTokens: 15 } }, toolResults: [] });
    send({ type: "agent_end", messages: [], willRetry: false });
    if (mode !== "hang" && mode !== "ignore-abort") {
      send({ type: "agent_settled", aborted: false });
    }
  } else if (record.type === "abort") {
    if (mode === "ignore-abort") {
      return;
    }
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

before(async () => {
  workDir = await mkdtemp(join(tmpdir(), "trex-pi-rpc-test-"));
  fakePi = join(workDir, "fake-pi.mjs");
  await writeFile(fakePi, FAKE_PI, "utf8");
  await chmod(fakePi, 0o755);
});

after(async () => {
  await rm(workDir, { recursive: true, force: true });
});

test("buildPiArgs always disables Pi built-in tools", () => {
  const args = buildPiArgs({});
  assert.deepEqual(args.slice(0, 4), ["--mode", "rpc", "--no-session", "--no-tools"]);
  assert.ok(args.includes("--no-tools"));

  const withExtension = buildPiArgs({ extensionPath: "/tmp/trex-mcp.js", model: "openai/gpt-x" });
  assert.ok(withExtension.includes("--no-tools"));
  assert.deepEqual(withExtension.slice(-2), ["-e", "/tmp/trex-mcp.js"]);
});

test("prompt streams text, counts tool calls, and reconciles usage", async () => {
  const client = new PiRpcClient({ binaryPath: fakePi, env: { FAKE_PI_MODE: "normal" } });
  try {
    const result = await client.prompt("scan the engagement");
    assert.equal(result.status, "Completed");
    assert.equal(result.summaryText, "Working ");
    assert.equal(result.toolCallsExecuted, 1);
    assert.equal(result.turns, 1);
    assert.deepEqual(result.usage, { inputTokens: 10, outputTokens: 5, totalTokens: 15 });
    assert.match(result.toolOutcomes[0] ?? "", /trex\.list_tools: ok/);
  } finally {
    await client.dispose();
  }
});

test("approval-required tool output maps to ApprovalRequired", async () => {
  const client = new PiRpcClient({ binaryPath: fakePi, env: { FAKE_PI_MODE: "approval" } });
  try {
    const result = await client.prompt("activate the tool");
    assert.equal(result.status, "ApprovalRequired");
  } finally {
    await client.dispose();
  }
});

test("abort settles an in-flight run", async () => {
  const client = new PiRpcClient({ binaryPath: fakePi, env: { FAKE_PI_MODE: "hang" } });
  try {
    const run = client.prompt("hang until aborted");
    setTimeout(() => client.abort(), 100);
    const result = await run;
    assert.equal(result.status, "Aborted");
  } finally {
    await client.dispose();
  }
});

test("abort escalates to SIGKILL when Pi ignores it", async () => {
  const client = new PiRpcClient({ binaryPath: fakePi, env: { FAKE_PI_MODE: "ignore-abort" } });
  try {
    const started = Date.now();
    const run = client.prompt("ignore the abort");
    setTimeout(() => client.abort(), 100);
    const result = await run;
    assert.equal(result.status, "Failed");
    assert.ok(Date.now() - started < 6_000, "escalation should kill the process group within the grace period");
  } finally {
    await client.dispose();
  }
});
