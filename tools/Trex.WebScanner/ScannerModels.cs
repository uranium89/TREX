namespace Trex.WebScanner;

/// <summary>An expected, non-permissive scanner failure reported to the caller.</summary>
public sealed class ScannerException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>One captured HTTP exchange. Header values are redacted before serialization.</summary>
public sealed record ScannerFlow(
    string Method,
    string Url,
    string Host,
    int Port,
    string StatusLine,
    int StatusCode,
    string ContentType,
    long ResponseSizeBytes,
    IReadOnlyDictionary<string, string> RequestHeaders,
    IReadOnlyDictionary<string, string> ResponseHeaders,
    string RawResponseHead,
    string ResponseBodyExcerpt);

/// <summary>A structured, non-destructive observation about the target.</summary>
public sealed record ScannerObservation(string Kind, string Name, string Value);

/// <summary>
/// A non-destructive candidate issue. <see cref="EvidenceQuote"/> is always an exact
/// substring of the captured response text for the referenced flow.
/// </summary>
public sealed record CandidateFinding(
    string Title,
    string Severity,
    string AffectedHost,
    int AffectedPort,
    string Description,
    string EvidenceQuote);

public sealed record DiscoveredEndpoint(string Url, string Method, string SourceTag);

/// <summary>Stable JSON output contract shared by all three scanner tools.</summary>
public sealed record ScannerOutput(
    IReadOnlyList<ScannerFlow> Flows,
    IReadOnlyList<ScannerObservation> Observations,
    IReadOnlyList<CandidateFinding> CandidateFindings,
    IReadOnlyList<DiscoveredEndpoint> DiscoveredEndpoints)
{
    public static ScannerOutput Empty { get; } = new([], [], [], []);
}