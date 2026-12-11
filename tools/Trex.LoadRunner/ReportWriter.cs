using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Trex.LoadRunner;

public static class ReportWriter
{
    private static readonly JsonSerializerOptions ReportJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static async Task WriteAsync(
        LoadRunReport report,
        string outputDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);

        Directory.CreateDirectory(outputDirectory);
        var stamp = report.StartedAtUtc.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var prefix = $"load-{stamp}";
        var json = JsonSerializer.Serialize(report, ReportJsonOptions);
        await File.WriteAllTextAsync(
            Path.Combine(outputDirectory, $"{prefix}.json"), json, cancellationToken).ConfigureAwait(false);
        await File.WriteAllTextAsync(
            Path.Combine(outputDirectory, "latest.json"), json, cancellationToken).ConfigureAwait(false);
        await File.WriteAllTextAsync(
            Path.Combine(outputDirectory, "latest.md"), ToMarkdown(report), cancellationToken)
            .ConfigureAwait(false);
    }

    public static string ToConsole(LoadRunReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var builder = new StringBuilder();
        builder.AppendLine(
            CultureInfo.InvariantCulture,
            $"TREX load run: profile={report.Options.Profile} "
            + $"duration={report.Options.DurationSeconds}s soak={report.Options.SoakSeconds}s "
            + $"concurrency={report.Options.Concurrency}");
        builder.AppendLine(CultureInfo.InvariantCulture, $"Machine: {report.Machine}");
        foreach (var scenario in report.Scenarios)
        {
            builder.AppendLine(
                CultureInfo.InvariantCulture,
                $"[{(scenario.Passed ? "PASS" : "FAIL")}] {scenario.Name}");
            foreach (var metric in scenario.Metrics)
            {
                builder.AppendLine(
                    CultureInfo.InvariantCulture,
                    $"    {metric.Name,-16} n={metric.Count,6} err={metric.Errors,4} "
                    + $"p50={metric.P50Ms,7:F1}ms p95={metric.P95Ms,7:F1}ms "
                    + $"p99={metric.P99Ms,7:F1}ms max={metric.MaxMs,7:F1}ms");
            }

            foreach (var measurement in scenario.Measurements)
            {
                builder.AppendLine(
                    CultureInfo.InvariantCulture,
                    $"    {measurement.Key,-28} {measurement.Value.ToString("F2", CultureInfo.InvariantCulture)}");
            }

            foreach (var detail in scenario.Details)
            {
                builder.AppendLine(
                    CultureInfo.InvariantCulture, $"    {detail.Key}={detail.Value}");
            }

            foreach (var failure in scenario.Failures)
            {
                builder.AppendLine(CultureInfo.InvariantCulture, $"    ! {failure}");
            }
        }

        builder.AppendLine(report.Passed ? "RESULT: PASS" : "RESULT: FAIL");
        return builder.ToString();
    }

    private static string ToMarkdown(LoadRunReport report)
    {
        var builder = new StringBuilder();
        builder.AppendLine("# TREX load/soak run");
        builder.AppendLine();
        builder.AppendLine(CultureInfo.InvariantCulture, $"- Started: {report.StartedAtUtc:O}");
        builder.AppendLine(CultureInfo.InvariantCulture, $"- Completed: {report.CompletedAtUtc:O}");
        builder.AppendLine(CultureInfo.InvariantCulture, $"- Machine: {report.Machine}");
        builder.AppendLine(
            CultureInfo.InvariantCulture,
            $"- Profile: `{report.Options.Profile}`, API duration {report.Options.DurationSeconds}s, "
            + $"soak {report.Options.SoakSeconds}s, concurrency {report.Options.Concurrency}");
        builder.AppendLine();
        builder.AppendLine("## Scenarios");
        builder.AppendLine();
        builder.AppendLine("| Scenario | Result | Metric | n | Errors | p50 ms | p95 ms | p99 ms | max ms |");
        builder.AppendLine("| --- | --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |");
        foreach (var scenario in report.Scenarios)
        {
            foreach (var metric in scenario.Metrics)
            {
                builder.AppendLine(
                    CultureInfo.InvariantCulture,
                    $"| {scenario.Name} | {(scenario.Passed ? "PASS" : "FAIL")} | `{metric.Name}` "
                    + $"| {metric.Count} | {metric.Errors} | {metric.P50Ms:F1} | {metric.P95Ms:F1} "
                    + $"| {metric.P99Ms:F1} | {metric.MaxMs:F1} |");
            }
        }

        builder.AppendLine();
        builder.AppendLine("## Measurements");
        builder.AppendLine();
        foreach (var scenario in report.Scenarios)
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"### {scenario.Name}");
            builder.AppendLine();
            foreach (var measurement in scenario.Measurements)
            {
                builder.AppendLine(CultureInfo.InvariantCulture, $"- `{measurement.Key}` = {measurement.Value:F2}");
            }

            foreach (var failure in scenario.Failures)
            {
                builder.AppendLine(CultureInfo.InvariantCulture, $"- **Failure:** {failure}");
            }

            builder.AppendLine();
        }

        if (report.Resources.Count > 0)
        {
            builder.AppendLine("## Resource samples");
            builder.AppendLine();
            builder.AppendLine("| Elapsed s | Working set MiB | Managed MiB | Threads | DB connections |");
            builder.AppendLine("| ---: | ---: | ---: | ---: | ---: |");
            foreach (var sample in report.Resources)
            {
                builder.AppendLine(
                    CultureInfo.InvariantCulture,
                    $"| {sample.ElapsedSeconds:F1} | {sample.WorkingSetMb:F1} | {sample.ManagedMemoryMb:F1} "
                    + $"| {sample.Threads} | {sample.DatabaseConnections} |");
            }
        }

        builder.AppendLine();
        builder.AppendLine(report.Passed ? "**Overall: PASS**" : "**Overall: FAIL**");
        return builder.ToString();
    }
}