# Observability baseline

Operational service-level objectives and the repeatable load/soak harness are documented in
[`docs/slo.md`](slo.md). Recorded results and known bottlenecks are in
[`docs/operations/load-and-soak-results.md`](operations/load-and-soak-results.md).

TREX uses OpenTelemetry for traces and metrics and a structured JSON console log pipeline
with redaction enabled by default. All telemetry is local or sent to an operator-controlled
collector; the baseline never contacts a model provider or assessment target.

## What is collected

| Signal | Baseline |
| --- | --- |
| Traces | ASP.NET Core requests and outbound `HttpClient` calls. `/health` is excluded to reduce noise. |
| Metrics | ASP.NET Core, `HttpClient`, and .NET runtime metrics. |
| Logs | Structured JSON on stdout with redacted message, exception, and scope attributes. |

OpenTelemetry log export is also enabled when an OTLP endpoint is configured. The same
redacting processor runs before the exporter.

## Configuration

Values come from `appsettings.json`, environment variables, or a secret store:

| Setting | Default | Purpose |
| --- | --- | --- |
| `Observability:ServiceName` | `trex-api` | Resource service name. |
| `Observability:UseConsoleLogging` | `true` | Emit structured JSON logs to stdout. |
| `Observability:UseConsoleExporters` | `false` (`true` in Development) | Print trace/metric exporter output when OTLP is not configured. |
| `Observability:OtlpEndpoint` | unset | OTLP endpoint, e.g. `http://otel-collector:4317`. |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | unset | Standard OpenTelemetry override; takes precedence over the setting above. |
| `Logging:LogLevel:*` | framework defaults | Standard log filtering. |

Do not commit endpoints that contain credentials, API keys, or tenant identifiers. Use the
environment or a secret store.

## Redaction rules

`sensitive data redactor` applies two layers:

1. Structured attributes whose key contains a sensitive or target-derived fragment are
   replaced with `[REDACTED]`. Examples include `password`, `token`, `authorization`,
   `cookie`, `client_secret`, `target`, `response_body`, `tool_output`, `evidence`, and
   `payload`.
2. Free-form messages replace bearer tokens, JWTs, GitHub/AWS access keys, secret
   assignments, connection-string passwords, and target assignments. Exception text and
   common scope shapes are sanitized too.

This is defense in depth, **not permission** to log target content. Do not log raw HTTP
bodies, tool output, credentials, or evidence quotes. When in doubt, log identifiers and
counts, not content.

## Local development

```sh
dotnet run --project src/Trex.Api
```

Development enables console trace/metric exporters, so the terminal shows structured JSON
logs plus spans and metrics. To send everything to a local collector instead:

```sh
export OTEL_EXPORTER_OTLP_ENDPOINT='http://localhost:4317'
dotnet run --project src/Trex.Api
```

No collector or credentials are required for the default local baseline.

## Verification

```sh
dotnet test tests/Trex.Observability.Tests
```

The tests verify that secret assignments, bearer/JWT/provider tokens, sensitive attribute
keys, target-derived attribute keys, and scope values do not appear in exported log records.
The API host test also confirms that the redacting JSON formatter is configured and that the
health endpoint still works.
