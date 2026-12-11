using System.Globalization;

namespace Trex.LoadRunner;

/// <summary>
/// Command-line options for the repeatable load/soak harness. Defaults are intentionally
/// modest so a smoke run completes quickly; the soak profile raises the durations.
/// </summary>
public sealed record RunnerOptions
{
    public string Profile { get; init; } = "smoke";

    public string OutputDirectory { get; init; } = "artifacts/load";

    public int Concurrency { get; init; } = 8;

    public int DurationSeconds { get; init; } = 20;

    public int SoakSeconds { get; init; } = 60;

    public int QueueItems { get; init; } = 200;

    public int EvidenceItems { get; init; } = 100;

    public int SeedEngagements { get; init; } = 12;

    public bool RunSoak { get; init; } = true;

    public static RunnerOptions Parse(string[] args)
    {
        var options = new RunnerOptions();
        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            var value = index + 1 < args.Length ? args[index + 1] : null;
            options = argument switch
            {
                "--profile" => options with { Profile = Require(value, argument) },
                "--output" => options with { OutputDirectory = Require(value, argument) },
                "--concurrency" => options with { Concurrency = PositiveInt(value, argument) },
                "--duration-seconds" => options with { DurationSeconds = PositiveInt(value, argument) },
                "--soak-seconds" => options with { SoakSeconds = PositiveInt(value, argument) },
                "--queue-items" => options with { QueueItems = PositiveInt(value, argument) },
                "--evidence-items" => options with { EvidenceItems = PositiveInt(value, argument) },
                "--seed-engagements" => options with { SeedEngagements = NonNegativeInt(value, argument) },
                "--skip-soak" => options with { RunSoak = false },
                _ => throw new ArgumentException($"Unknown argument '{argument}'.")
            };

            if (argument is not "--skip-soak")
            {
                index++;
            }
        }

        if (options.Profile is "soak" && options.DurationSeconds == 20 && options.SoakSeconds == 60)
        {
            options = options with { DurationSeconds = 60, SoakSeconds = 900 };
        }

        if (options.Profile is not ("smoke" or "soak"))
        {
            throw new ArgumentException("Profile must be 'smoke' or 'soak'.");
        }

        if (options.Concurrency is < 1 or > 256)
        {
            throw new ArgumentException("Concurrency must be between 1 and 256.");
        }

        return options;
    }

    private static string Require(string? value, string argument) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException($"Argument '{argument}' requires a value.")
            : value;

    private static int PositiveInt(string? value, string argument) =>
        int.TryParse(Require(value, argument), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            && parsed > 0
            ? parsed
            : throw new ArgumentException($"Argument '{argument}' requires a positive integer.");

    private static int NonNegativeInt(string? value, string argument) =>
        int.TryParse(Require(value, argument), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            && parsed >= 0
            ? parsed
            : throw new ArgumentException($"Argument '{argument}' requires a non-negative integer.");
}