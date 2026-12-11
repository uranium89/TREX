using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;

using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Trex.Infrastructure.Observability;

/// <summary>
/// Wires OpenTelemetry traces/metrics and structured, redacted logging.
/// </summary>
public static class ObservabilityServiceCollectionExtensions
{
    public static IServiceCollection AddTrexObservability(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var logProcessor = new RedactingLogProcessor();
        services.AddSingleton(logProcessor);

        var otlpEndpointValue =
            configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]
            ?? configuration["Observability:OtlpEndpoint"];
        Uri? otlpEndpoint = null;
        var hasOtlpEndpoint =
            !string.IsNullOrWhiteSpace(otlpEndpointValue)
            && Uri.TryCreate(otlpEndpointValue, UriKind.Absolute, out otlpEndpoint);
        var useConsoleExporters = configuration.GetValue("Observability:UseConsoleExporters", defaultValue: false);
        var useConsoleLogging = configuration.GetValue("Observability:UseConsoleLogging", defaultValue: true);

        services.AddLogging(logging =>
        {
            logging.ClearProviders();

            if (useConsoleLogging)
            {
                logging.AddConsole(options => options.FormatterName = RedactingJsonConsoleFormatter.FormatterName);
                logging.AddConsoleFormatter<RedactingJsonConsoleFormatter, JsonConsoleFormatterOptions>(
                    options =>
                    {
                        options.IncludeScopes = true;
                        options.UseUtcTimestamp = true;
                    });
            }

            if (hasOtlpEndpoint)
            {
                logging.AddOpenTelemetry(options =>
                {
                    options.AddProcessor(logProcessor);
                    options.AddOtlpExporter(exporter => exporter.Endpoint = otlpEndpoint!);
                });
            }
        });

        var serviceName = configuration["Observability:ServiceName"] ?? "trex-api";
        var serviceVersion =
            typeof(ObservabilityServiceCollectionExtensions).Assembly.GetName().Version?.ToString()
            ?? "0.0.0";

        services
            .AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName, serviceVersion: serviceVersion))
            .WithTracing(tracing =>
            {
                tracing
                    .AddAspNetCoreInstrumentation(options =>
                        options.Filter = context => !context.Request.Path.StartsWithSegments("/health"))
                    .AddHttpClientInstrumentation();

                if (hasOtlpEndpoint)
                {
                    tracing.AddOtlpExporter(options => options.Endpoint = otlpEndpoint!);
                }
                else if (useConsoleExporters)
                {
                    tracing.AddConsoleExporter();
                }
            })
            .WithMetrics(metrics =>
            {
                metrics
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation();

                if (hasOtlpEndpoint)
                {
                    metrics.AddOtlpExporter(options => options.Endpoint = otlpEndpoint!);
                }
                else if (useConsoleExporters)
                {
                    metrics.AddConsoleExporter();
                }
            });

        return services;
    }
}