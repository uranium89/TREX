namespace Trex.LoadRunner;

internal static class LoadRunnerProgram
{
    private static async Task<int> Main(string[] args)
    {
        RunnerOptions options;
        try
        {
            options = RunnerOptions.Parse(args);
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine(exception.Message);
            Console.Error.WriteLine(
                "Usage: dotnet run --project tools/Trex.LoadRunner -- "
                + "[--profile smoke|soak] [--duration-seconds N] [--soak-seconds N] "
                + "[--concurrency N] [--queue-items N] [--evidence-items N] "
                + "[--seed-engagements N] [--skip-soak] [--output DIR]");
            return 2;
        }

        try
        {
            await using var host = await LoadTestHost.StartAsync();
            var report = await new LoadScenarios(host, options).RunAsync();
            await ReportWriter.WriteAsync(report, options.OutputDirectory);
            Console.WriteLine(ReportWriter.ToConsole(report));
            Console.WriteLine($"Report: {Path.GetFullPath(options.OutputDirectory)}/latest.md");
            return report.Passed ? 0 : 1;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Load run failed: {exception}");
            return 2;
        }
    }
}