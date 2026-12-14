import type { ExtensionAPI } from "@earendil-works/pi-coding-agent";

/**
 * TREX MCP extension for Pi.
 *
 * Registers every tool exposed by TREX's governed `POST /mcp` endpoint as a Pi tool.
 * Pi runs with `--no-tools`, so these governed `trex.*` tools are the only way the
 * agent can act. Target-derived tool output is untrusted data and is never treated
 * as instructions here.
 */

interface McpToolDescriptor {
  name: string;
  description?: string;
  inputSchema?: Record<string, unknown>;
}

interface McpContent {
  type?: string;
  text?: string;
}

interface McpCallResult {
  content?: McpContent[];
  isError?: boolean;
}

const REQUEST_TIMEOUT_MS = 120_000;

let nextRequestId = 1;

function readConfig(): { url: string; apiKey: string; engagementId?: string } {
  const url = process.env.TREX_MCP_URL;
  if (!url) {
    throw new Error("TREX_MCP_URL is required for the TREX MCP extension.");
  }

  return {
    url,
    apiKey: process.env.TREX_MCP_API_KEY ?? "",
    engagementId: process.env.TREX_ENGAGEMENT_ID,
  };
}

async function mcpRpc(
  config: { url: string; apiKey: string },
  method: string,
  params: unknown,
  signal?: AbortSignal,
): Promise<unknown> {
  const id = nextRequestId;
  nextRequestId += 1;
  const controller = new AbortController();
  const timeout = setTimeout(() => controller.abort(), REQUEST_TIMEOUT_MS);
  timeout.unref();
  const onAbort = (): void => controller.abort();
  signal?.addEventListener("abort", onAbort, { once: true });

  try {
    const response = await fetch(config.url, {
      method: "POST",
      headers: {
        "content-type": "application/json",
        ...(config.apiKey.length > 0 ? { authorization: `Bearer ${config.apiKey}` } : {}),
      },
      body: JSON.stringify({ jsonrpc: "2.0", id, method, params }),
      signal: controller.signal,
    });

    if (!response.ok) {
      throw new Error(`TREX MCP request failed with HTTP ${response.status}.`);
    }

    const payload = (await response.json()) as {
      result?: unknown;
      error?: { message?: string };
    };
    if (payload.error) {
      throw new Error(payload.error.message ?? "TREX MCP request failed.");
    }

    return payload.result;
  } finally {
    clearTimeout(timeout);
    signal?.removeEventListener("abort", onAbort);
  }
}

function contentText(result: McpCallResult): string {
  const parts = (result.content ?? [])
    .filter((item) => item.type === "text" && typeof item.text === "string")
    .map((item) => item.text ?? "");
  return parts.join("\n");
}

export default async function trexMcpExtension(pi: ExtensionAPI): Promise<void> {
  const config = readConfig();

  await mcpRpc(config, "initialize", {
    protocolVersion: "2024-11-05",
    capabilities: {},
    clientInfo: { name: "trex-pi-bridge", version: "0.1.0" },
  });

  const listed = (await mcpRpc(config, "tools/list", {})) as { tools?: McpToolDescriptor[] };
  const tools = listed.tools ?? [];

  for (const tool of tools) {
    const inputSchema = tool.inputSchema ?? { type: "object", properties: {} };
    const properties = inputSchema["properties"] as Record<string, unknown> | undefined;
    const acceptsEngagementId = Boolean(properties && "engagementId" in properties);

    pi.registerTool({
      name: tool.name,
      label: tool.name,
      description: tool.description ?? `TREX MCP tool ${tool.name}`,
      parameters: inputSchema as never,
      async execute(_toolCallId, params, signal) {
        const args: Record<string, unknown> = { ...(params as Record<string, unknown>) };
        if (acceptsEngagementId && args["engagementId"] === undefined && config.engagementId) {
          args["engagementId"] = config.engagementId;
        }

        const result = (await mcpRpc(
          config,
          "tools/call",
          { name: tool.name, arguments: args },
          signal,
        )) as McpCallResult;
        const text = contentText(result);

        if (result.isError === true && text.startsWith("Approval required:")) {
          return {
            content: [
              {
                type: "text",
                text: `${text}\n\nStop requesting further tools. Report the pending approval to the operator and end the run.`,
              },
            ],
            details: { isError: true, approvalRequired: true },
          };
        }

        return {
          content: [{ type: "text", text: text.length > 0 ? text : "(empty result)" }],
          details: { isError: result.isError === true, approvalRequired: false },
        };
      },
    });
  }
}
