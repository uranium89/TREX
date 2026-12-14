using System.Text.Json;
using System.Text.Json.Serialization;

using Trex.WebScanner;

return await ScannerCli.RunAsync(args, Console.Out, Console.Error);

/// <summary>
/// JSON stdin/stdout boundary of the scanner. The tool name and a single JSON arguments
/// payload are passed as argv by the governed sandbox adapter; no shell is involved.
/// </summary>
internal static class ScannerCli
{
    public static async Task<int> RunAsync(
        string[] args,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Length < 3 || !string.Equals(args[1], "--arguments", StringComparison.Ordinal))
        {
            await error
                .WriteLineAsync("Usage: Trex.WebScanner <tool-name> --arguments <json>")
                .ConfigureAwait(false);
            return 2;
        }

        try
        {
            using var document = JsonDocument.Parse(args[2]);
            var result = await WebScannerRunner
                .RunAsync(args[0], document.RootElement, fetcher: null, cancellationToken)
                .ConfigureAwait(false);
            await output
                .WriteLineAsync(JsonSerializer.Serialize(result, ScannerJson.Options))
                .ConfigureAwait(false);
            return 0;
        }
        catch (JsonException exception)
        {
            await error
                .WriteLineAsync($"Invalid JSON arguments: {exception.Message}")
                .ConfigureAwait(false);
            return 2;
        }
        catch (ScannerException exception)
        {
            await error.WriteLineAsync(exception.Message).ConfigureAwait(false);
            return 1;
        }
        catch (HttpRequestException exception)
        {
            await error
                .WriteLineAsync($"Target request failed: {exception.Message}")
                .ConfigureAwait(false);
            return 1;
        }
        catch (TaskCanceledException)
        {
            await error.WriteLineAsync("Target request timed out.").ConfigureAwait(false);
            return 1;
        }
    }
}

internal static class ScannerJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        WriteIndented = false
    };
}