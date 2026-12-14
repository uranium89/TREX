import { spawn, type ChildProcessWithoutNullStreams } from "node:child_process";
import { randomUUID } from "node:crypto";
import { mkdtemp, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";

/** Terminal status of one Pi RPC run. */
export type PiRunStatus = "Completed" | "ApprovalRequired" | "Failed" | "Aborted";

export interface PiTokenUsage {
  inputTokens: number;
  outputTokens: number;
  totalTokens: number;
}

export interface PiRunResult {
  status: PiRunStatus;
  summaryText: string;
  toolCallsExecuted: number;
  toolOutcomes: string[];
  usage: PiTokenUsage;
  turns: number;
  timedOut: boolean;
  maxTurnsExceeded: boolean;
  error?: string;
}

export interface PiRpcClientOptions {
  /** Executable to run. Defaults to PI_BINARY_PATH or `pi`. */
  binaryPath?: string;
  provider?: string;
  model?: string;
  thinking?: string;
  /** Extension file loaded with `-e`. Omitted for zero-tool completions. */
  extensionPath?: string;
  /** Extra system prompt appended to Pi's own prompt. */
  appendSystemPrompt?: string;
  /** Internal: resolved temporary file holding {@link appendSystemPrompt}. */
  appendSystemPromptFile?: string;
  timeoutSeconds?: number;
  maxTurns?: number;
  cwd?: string;
  env?: NodeJS.ProcessEnv;
}

export interface PiPromptOptions {
  signal?: AbortSignal;
}

interface PendingCommand {
  resolve: (value: Record<string, unknown>) => void;
  reject: (error: Error) => void;
}

interface ActiveRun {
  text: string;
  toolOutcomes: string[];
  toolCallsExecuted: number;
  turns: number;
  usage: PiTokenUsage;
  approvalPending: boolean;
  timedOut: boolean;
  maxTurnsExceeded: boolean;
  settled: boolean;
  resolve: (result: PiRunResult) => void;
  timer?: NodeJS.Timeout;
  abortTimer?: NodeJS.Timeout;
}

const MAX_TOOL_OUTCOME_CHARS = 500;
const MAX_SUMMARY_CHARS = 20_000;
const ABORT_GRACE_MS = 3_000;

/**
 * Builds the Pi CLI argument list. `--no-tools` is always present so Pi's built-in
 * bash/read/write/edit tools can never be enabled, whatever the caller asks for.
 */
export function buildPiArgs(options: PiRpcClientOptions): string[] {
  const args = ["--mode", "rpc", "--no-session", "--no-tools"];
  if (options.provider) {
    args.push("--provider", options.provider);
  }

  if (options.model) {
    args.push("--model", options.model);
  }

  if (options.thinking) {
    args.push("--thinking", options.thinking);
  }

  if (options.appendSystemPromptFile) {
    args.push("--append-system-prompt", options.appendSystemPromptFile);
  }

  if (options.extensionPath) {
    args.push("-e", options.extensionPath);
  }

  return args;
}

/**
 * Spawns Pi in RPC mode (`pi --mode rpc --no-session --no-tools`) and speaks strict
 * JSONL over stdin/stdout. One instance owns one child process and runs prompts one at
 * a time; the bridge server creates a fresh client per run so runs stay isolated.
 */
export class PiRpcClient {
  private readonly options: PiRpcClientOptions;
  private child?: ChildProcessWithoutNullStreams;
  private stdoutBuffer = "";
  private readonly pending = new Map<string, PendingCommand>();
  private activeRun?: ActiveRun;
  private systemPromptDir?: string;
  private disposed = false;
  private exitError?: Error;

  constructor(options: PiRpcClientOptions = {}) {
    this.options = options;
  }

  /** Starts the child process. Safe to call more than once. */
  async start(): Promise<void> {
    if (this.child) {
      return;
    }

    if (this.disposed) {
      throw new Error("PiRpcClient has been disposed.");
    }

    let appendSystemPromptFile: string | undefined;
    if (this.options.appendSystemPrompt) {
      this.systemPromptDir = await mkdtemp(join(tmpdir(), "trex-pi-prompt-"));
      appendSystemPromptFile = join(this.systemPromptDir, "system-prompt.txt");
      await writeFile(appendSystemPromptFile, this.options.appendSystemPrompt, "utf8");
    }

    const args = buildPiArgs({ ...this.options, appendSystemPromptFile });
    const binary = this.options.binaryPath ?? process.env.PI_BINARY_PATH ?? "pi";
    const child = spawn(binary, args, {
      cwd: this.options.cwd,
      env: { ...process.env, ...this.options.env },
      stdio: ["pipe", "pipe", "pipe"],
      detached: process.platform !== "win32",
    });
    this.child = child;

    child.stdout.setEncoding("utf8");
    child.stdout.on("data", (chunk: string) => this.onStdout(chunk));
    child.stderr.setEncoding("utf8");
    // Diagnostics only. Never parse stderr as protocol and never echo it back to callers,
    // because Pi may print model/provider details there.
    child.stderr.on("data", () => undefined);
    child.on("error", (error) => this.onExit(error));
    child.on("exit", (code, signal) => {
      this.onExit(
        this.disposed && code === 0
          ? undefined
          : new Error(`Pi process exited (code=${code ?? "null"}, signal=${signal ?? "none"}).`),
      );
    });
  }

  /** Sends a prompt and resolves once Pi reports `agent_settled`. */
  async prompt(message: string, options: PiPromptOptions = {}): Promise<PiRunResult> {
    await this.start();
    const child = this.requireChild();
    if (this.activeRun) {
      throw new Error("A Pi run is already active on this client.");
    }

    const id = randomUUID();
    let resolveRun!: (result: PiRunResult) => void;
    const result = new Promise<PiRunResult>((resolve) => {
      resolveRun = resolve;
    });
    const run: ActiveRun = {
      text: "",
      toolOutcomes: [],
      toolCallsExecuted: 0,
      turns: 0,
      usage: { inputTokens: 0, outputTokens: 0, totalTokens: 0 },
      approvalPending: false,
      timedOut: false,
      maxTurnsExceeded: false,
      settled: false,
      resolve: resolveRun,
    };
    this.activeRun = run;

    if (this.options.timeoutSeconds && this.options.timeoutSeconds > 0) {
      run.timer = setTimeout(() => {
        run.timedOut = true;
        this.abort();
      }, this.options.timeoutSeconds * 1000);
      run.timer.unref();
    }

    const onAbort = (): void => {
      this.abort();
    };
    options.signal?.addEventListener("abort", onAbort, { once: true });

    try {
      this.writeRecord({ id, type: "prompt", message });
      const settled = await result;
      return settled;
    } finally {
      options.signal?.removeEventListener("abort", onAbort);
      if (run.timer) {
        clearTimeout(run.timer);
      }
    }
  }

  /** Discovers authenticated providers/models. Never returns credentials. */
  async getAvailableModels(): Promise<unknown> {
    await this.start();
    const id = randomUUID();
    const response = new Promise<Record<string, unknown>>((resolve, reject) => {
      this.pending.set(id, { resolve, reject });
    });
    this.writeRecord({ id, type: "get_available_models" });
    const record = await response;
    return record["data"];
  }

  /** Requests an abort and escalates to SIGKILL on the process group after 3 seconds. */
  abort(): void {
    const child = this.child;
    const run = this.activeRun;
    if (!child) {
      return;
    }

    try {
      this.writeRecord({ type: "abort" });
    } catch {
      // stdin may already be closed; the kill escalation below still applies.
    }

    if (run && !run.abortTimer) {
      run.abortTimer = setTimeout(() => this.killProcessGroup("SIGKILL"), ABORT_GRACE_MS);
      run.abortTimer.unref();
    }
  }

  /** Closes stdin for an orderly shutdown and kills the child if it does not exit. */
  async dispose(): Promise<void> {
    this.disposed = true;
    const child = this.child;
    if (child) {
      try {
        child.stdin.end();
      } catch {
        // Already closed.
      }

      if (child.exitCode === null && child.signalCode === null) {
        await new Promise<void>((resolve) => {
          const timer = setTimeout(() => {
            this.killProcessGroup("SIGKILL");
            resolve();
          }, ABORT_GRACE_MS);
          timer.unref();
          child.once("exit", () => {
            clearTimeout(timer);
            resolve();
          });
        });
      }
    }

    this.child = undefined;
    if (this.systemPromptDir) {
      await rm(this.systemPromptDir, { recursive: true, force: true });
      this.systemPromptDir = undefined;
    }
  }

  private onStdout(chunk: string): void {
    this.stdoutBuffer += chunk;
    let newline = this.stdoutBuffer.indexOf("\n");
    while (newline >= 0) {
      const line = this.stdoutBuffer.slice(0, newline).replace(/\r$/, "");
      this.stdoutBuffer = this.stdoutBuffer.slice(newline + 1);
      if (line.trim().length > 0) {
        this.onRecord(line);
      }

      newline = this.stdoutBuffer.indexOf("\n");
    }
  }

  private onRecord(line: string): void {
    let record: Record<string, unknown>;
    try {
      record = JSON.parse(line) as Record<string, unknown>;
    } catch {
      return;
    }

    const type = record["type"];
    if (type === "response") {
      const id = record["id"];
      if (typeof id === "string") {
        const pending = this.pending.get(id);
        if (pending) {
          this.pending.delete(id);
          if (record["success"] === false) {
            pending.reject(new Error(String(record["error"] ?? "Pi command failed.")));
          } else {
            pending.resolve(record);
          }
        }
      }

      return;
    }

    const run = this.activeRun;
    if (!run || run.settled) {
      return;
    }

    switch (type) {
      case "message_update": {
        this.captureUsage(run, record["usage"]);
        const event = record["assistantMessageEvent"] as Record<string, unknown> | undefined;
        if (event?.["type"] === "text_delta" && typeof event["delta"] === "string") {
          run.text = (run.text + event["delta"]).slice(0, MAX_SUMMARY_CHARS);
        }

        break;
      }

      case "message_end": {
        const message = record["message"] as Record<string, unknown> | undefined;
        this.captureUsage(run, message?.["usage"]);
        break;
      }

      case "tool_execution_end": {
        run.toolCallsExecuted += 1;
        const name = typeof record["toolName"] === "string" ? record["toolName"] : "unknown";
        const summary = summarizeToolResult(record);
        run.toolOutcomes.push(`${name}: ${summary}`);
        if (summary.startsWith("Approval required:")) {
          run.approvalPending = true;
        }

        break;
      }

      case "turn_end": {
        run.turns += 1;
        const message = record["message"] as Record<string, unknown> | undefined;
        this.captureUsage(run, message?.["usage"]);
        const maxTurns = this.options.maxTurns;
        if (maxTurns && maxTurns > 0 && run.turns >= maxTurns) {
          run.maxTurnsExceeded = true;
          this.abort();
        }

        break;
      }

      case "agent_settled": {
        this.settle(record["aborted"] === true);
        break;
      }

      default:
        break;
    }
  }

  private settle(aborted: boolean): void {
    const run = this.activeRun;
    if (!run || run.settled) {
      return;
    }

    run.settled = true;
    if (run.timer) {
      clearTimeout(run.timer);
    }

    if (run.abortTimer) {
      clearTimeout(run.abortTimer);
    }

    let status: PiRunStatus;
    if (run.maxTurnsExceeded || run.timedOut || aborted) {
      status = "Aborted";
    } else if (run.approvalPending) {
      status = "ApprovalRequired";
    } else {
      status = "Completed";
    }

    this.activeRun = undefined;
    run.resolve({
      status,
      summaryText: run.text,
      toolCallsExecuted: run.toolCallsExecuted,
      toolOutcomes: run.toolOutcomes,
      usage: run.usage,
      turns: run.turns,
      timedOut: run.timedOut,
      maxTurnsExceeded: run.maxTurnsExceeded,
    });
  }

  private captureUsage(run: ActiveRun, usage: unknown): void {
    if (!usage || typeof usage !== "object") {
      return;
    }

    const record = usage as Record<string, unknown>;
    const input = toNonNegativeInt(record["input"]);
    const output = toNonNegativeInt(record["output"]);
    const total = toNonNegativeInt(record["totalTokens"]);
    run.usage = {
      inputTokens: Math.max(run.usage.inputTokens, input),
      outputTokens: Math.max(run.usage.outputTokens, output),
      totalTokens: Math.max(run.usage.totalTokens, total, input + output),
    };
  }

  private onExit(error?: Error): void {
    if (error) {
      this.exitError = error;
    }

    for (const [id, pending] of this.pending) {
      this.pending.delete(id);
      pending.reject(error ?? new Error("Pi process exited."));
    }

    const run = this.activeRun;
    if (run && !run.settled) {
      run.settled = true;
      if (run.timer) {
        clearTimeout(run.timer);
      }

      if (run.abortTimer) {
        clearTimeout(run.abortTimer);
      }

      this.activeRun = undefined;
      run.resolve({
        status: error ? "Failed" : "Completed",
        summaryText: run.text,
        toolCallsExecuted: run.toolCallsExecuted,
        toolOutcomes: run.toolOutcomes,
        usage: run.usage,
        turns: run.turns,
        timedOut: run.timedOut,
        maxTurnsExceeded: run.maxTurnsExceeded,
        error: error?.message,
      });
    }
  }

  private writeRecord(record: Record<string, unknown>): void {
    const child = this.requireChild();
    if (!child.stdin.writable) {
      throw this.exitError ?? new Error("Pi stdin is not writable.");
    }

    child.stdin.write(`${JSON.stringify(record)}\n`);
  }

  private requireChild(): ChildProcessWithoutNullStreams {
    if (!this.child) {
      throw new Error("Pi process is not running.");
    }

    return this.child;
  }

  private killProcessGroup(signal: NodeJS.Signals): void {
    const child = this.child;
    if (!child || child.pid === undefined) {
      return;
    }

    try {
      if (process.platform !== "win32") {
        process.kill(-child.pid, signal);
      } else {
        child.kill(signal);
      }
    } catch {
      try {
        child.kill(signal);
      } catch {
        // Process already gone.
      }
    }
  }
}

function summarizeToolResult(record: Record<string, unknown>): string {
  const result = record["result"] as Record<string, unknown> | undefined;
  const content = result?.["content"];
  let text = "";
  if (Array.isArray(content)) {
    text = content
      .map((item) => {
        const block = item as Record<string, unknown>;
        return block["type"] === "text" && typeof block["text"] === "string" ? block["text"] : "";
      })
      .filter((part) => part.length > 0)
      .join("\n");
  }

  if (text.length === 0 && typeof record["error"] === "string") {
    text = record["error"];
  }

  if (text.length === 0) {
    text = record["isError"] === true ? "tool failed" : "ok";
  }

  return text.slice(0, MAX_TOOL_OUTCOME_CHARS);
}

function toNonNegativeInt(value: unknown): number {
  return typeof value === "number" && Number.isFinite(value) && value > 0 ? Math.floor(value) : 0;
}
