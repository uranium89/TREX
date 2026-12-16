using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;

using Trex.Application.Engagements;
using Trex.Application.Findings;
using Trex.Application.Governance;
using Trex.Application.Identity;
using Trex.Application.Time;
using Trex.Domain.Engagements;
using Trex.Domain.Findings;
using Trex.Domain.Governance;

namespace Trex.Application.Reporting;

public enum ReportFormat
{
    Markdown,
    Html,
    Pdf
}

public sealed record ReportDocument(string FileName, string ContentType, byte[] Content);

public sealed record ReportFinding(
    string Title,
    string Summary,
    string OriginalClaim,
    FindingStatus Status,
    decimal CvssScore,
    string? CweId,
    string AffectedHost,
    int AffectedPort,
    IReadOnlyList<string> EvidenceReferences,
    string? LatestRetest);

public sealed record ReportModel(
    Guid EngagementId,
    string EngagementName,
    EngagementState State,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset GeneratedAtUtc,
    string? RoeReference,
    DateTimeOffset? RoeValidFromUtc,
    DateTimeOffset? RoeValidUntilUtc,
    IReadOnlyList<string> ScopeRules,
    IReadOnlyList<ReportFinding> Findings);

public interface IPdfRenderer
{
    byte[] Render(string title, IReadOnlyList<string> lines);
}

public sealed class ReportService
{
    private readonly IEngagementRepository _engagements;
    private readonly IRoeRepository _roeRepository;
    private readonly IFindingRepository _findings;
    private readonly IAuthorizationService _authorization;
    private readonly IPdfRenderer _pdf;
    private readonly IClock _clock;
    private readonly ITenantContext? _tenant;

    public ReportService(
        IEngagementRepository engagements,
        IRoeRepository roeRepository,
        IFindingRepository findings,
        IAuthorizationService authorization,
        IPdfRenderer pdf,
        IClock clock,
        ITenantContext? tenant = null)
    {
        _engagements = engagements ?? throw new ArgumentNullException(nameof(engagements));
        _roeRepository = roeRepository ?? throw new ArgumentNullException(nameof(roeRepository));
        _findings = findings ?? throw new ArgumentNullException(nameof(findings));
        _authorization = authorization ?? throw new ArgumentNullException(nameof(authorization));
        _pdf = pdf ?? throw new ArgumentNullException(nameof(pdf));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _tenant = tenant;
    }

    public async Task<ReportModel> BuildModelAsync(
        AuthenticatedUser user,
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        _authorization.EnsureTenant(user, tenantId);
        _authorization.EnsurePermission(user, Capability.ViewReports);
        TenantGuard.Ensure(_tenant, tenantId);

        var engagement = await _engagements.FindAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new EngagementNotFoundException(tenantId, engagementId);
        var roe = await _roeRepository
            .FindCurrentApprovedAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);
        var findings = await _findings
            .ListForEngagementAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);

        var reportFindings = new List<ReportFinding>();
        foreach (var finding in findings)
        {
            var retests = await _findings
                .ListRetestsAsync(tenantId, finding.Id, cancellationToken)
                .ConfigureAwait(false);
            reportFindings.Add(new ReportFinding(
                finding.Title,
                finding.Summary,
                finding.OriginalClaim,
                finding.Status,
                finding.CvssScore,
                finding.CweId,
                finding.AffectedHost,
                finding.AffectedPort,
                finding.Evidence.Select(reference =>
                    $"evidence:{reference.EvidenceId:D}:{reference.Direction}").ToArray(),
                retests.Count == 0 ? null : retests[^1].Result.ToString()));
        }

        return new ReportModel(
            engagement.Id,
            engagement.Name,
            engagement.State,
            engagement.CreatedAtUtc,
            _clock.UtcNow,
            roe?.AuthorizationReference,
            roe?.ValidFromUtc,
            roe?.ValidUntilUtc,
            roe is null
                ? []
                : roe.AllowRules.Select(rule => $"allow {rule.Pattern}").ToArray(),
            reportFindings);
    }

    public async Task<ReportDocument> GenerateAsync(
        AuthenticatedUser user,
        string tenantId,
        Guid engagementId,
        ReportFormat format,
        CancellationToken cancellationToken = default)
    {
        var model = await BuildModelAsync(user, tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);

        var stem = $"trex-{model.EngagementId:D}-{model.GeneratedAtUtc:yyyyMMddHHmmss}";
        return format switch
        {
            ReportFormat.Markdown => new ReportDocument(
                stem + ".md", "text/markdown; charset=utf-8", Encoding.UTF8.GetBytes(RenderMarkdown(model))),
            ReportFormat.Html => new ReportDocument(
                stem + ".html", "text/html; charset=utf-8", Encoding.UTF8.GetBytes(RenderHtml(model))),
            ReportFormat.Pdf => new ReportDocument(
                stem + ".pdf", "application/pdf", _pdf.Render(model.EngagementName, MarkdownLines(model))),
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };
    }

    public static string RenderMarkdown(ReportModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var builder = new StringBuilder();
        builder.Append("# TREX assessment report: ").AppendLine(model.EngagementName)
            .AppendLine()
            .Append("- Engagement: `").Append(model.EngagementId.ToString("D")).AppendLine("`")
            .Append("- State: ").AppendLine(model.State.ToString())
            .Append("- Created: ").AppendLine(model.CreatedAtUtc.ToString("O"))
            .Append("- Generated: ").AppendLine(model.GeneratedAtUtc.ToString("O"))
            .Append("- Authorization: ").AppendLine(model.RoeReference ?? "No current approved RoE")
            .Append("- Validity: ")
            .Append(model.RoeValidFromUtc?.ToString("O") ?? "n/a")
            .Append(" to ")
            .AppendLine(model.RoeValidUntilUtc?.ToString("O") ?? "n/a")
            .AppendLine()
            .AppendLine("## Scope")
            .AppendLine();
        if (model.ScopeRules.Count == 0)
        {
            builder.AppendLine("No scope rules are available.");
        }
        else
        {
            foreach (var rule in model.ScopeRules)
            {
                builder.Append("- ").AppendLine(rule);
            }
        }

        builder.AppendLine()
            .AppendLine("## Methodology and limitations")
            .AppendLine()
            .AppendLine("Findings marked Proposed are agent hypotheses and are not verified.")
            .AppendLine("Verified findings include an evidence reference and an exact quote match.")
            .AppendLine("Evidence is redacted at capture; original secrets are not retained.")
            .AppendLine()
            .AppendLine("## Findings")
            .AppendLine();

        if (model.Findings.Count == 0)
        {
            builder.AppendLine("No findings were recorded.");
        }

        foreach (var finding in model.Findings)
        {
            builder.Append("### ").AppendLine(SingleLine(finding.Title))
                .Append("- Status: ").AppendLine(finding.Status == FindingStatus.Verified
                    ? "Verified"
                    : "Hypothesis / not verified")
                .Append("- CVSS v4 score: ").AppendLine(finding.CvssScore.ToString("0.0", CultureInfo.InvariantCulture))
                .Append("- CWE: ").AppendLine(SingleLine(finding.CweId ?? "n/a"))
                .Append("- Asset: ").Append(SingleLine(finding.AffectedHost)).Append(':')
                .AppendLine(finding.AffectedPort.ToString(CultureInfo.InvariantCulture));
            AppendQuoted(builder, "Summary", finding.Summary);
            AppendQuoted(builder, "Original claim", finding.OriginalClaim);
            AppendQuoted(builder, "Retest", finding.LatestRetest);
            builder.AppendLine("- Evidence:");
            foreach (var reference in finding.EvidenceReferences)
            {
                builder.Append("  - `").Append(OneLine(reference)).AppendLine("`");
            }

            builder.AppendLine();
        }

        return builder.ToString();
    }

    /// <summary>
    /// Untrusted text must not be able to inject Markdown structure: single-line fields lose
    /// control characters and are escaped, multi-line fields are rendered as blockquotes
    /// with every line prefixed.
    /// </summary>
    private static string SingleLine(string? value) => EscapeMarkdown(OneLine(value));

    private static string OneLine(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length);
        foreach (var character in value.Trim())
        {
            if (character is '\r' or '\n')
            {
                if (builder.Length > 0 && builder[^1] != ' ')
                {
                    builder.Append(' ');
                }
            }
            else if (!char.IsControl(character))
            {
                builder.Append(character);
            }
        }

        return builder.ToString().Trim();
    }

    private static string EscapeMarkdown(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            if (character is '\\' or '`' or '*' or '_' or '[' or ']' or '<' or '>' or '|' or '#')
            {
                builder.Append('\\');
            }

            builder.Append(character);
        }

        return builder.ToString();
    }

    private static void AppendQuoted(StringBuilder builder, string label, string? value)
    {
        builder.Append("- ").Append(label).AppendLine(":");
        foreach (var line in (value ?? "none").ReplaceLineEndings("\n").Split('\n'))
        {
            builder.Append("  > ").AppendLine(line);
        }
    }

    public static string RenderHtml(ReportModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var encoder = HtmlEncoder.Default;
        var builder = new StringBuilder();
        builder.Append("<!doctype html><html><head><meta charset=\"utf-8\"><title>")
            .Append(encoder.Encode(model.EngagementName))
            .Append("</title></head><body><h1>TREX assessment report: ")
            .Append(encoder.Encode(model.EngagementName))
            .Append("</h1><dl><dt>Engagement</dt><dd><code>")
            .Append(model.EngagementId.ToString("D"))
            .Append("</code></dd><dt>State</dt><dd>")
            .Append(encoder.Encode(model.State.ToString()))
            .Append("</dd><dt>Authorization</dt><dd>")
            .Append(encoder.Encode(model.RoeReference ?? "No current approved RoE"))
            .Append("</dd><dt>Generated</dt><dd>")
            .Append(model.GeneratedAtUtc.ToString("O"))
            .Append("</dd></dl><h2>Scope</h2><ul>");
        foreach (var rule in model.ScopeRules)
        {
            builder.Append("<li>").Append(encoder.Encode(rule)).Append("</li>");
        }

        builder.Append("</ul><h2>Methodology and limitations</h2>")
            .Append("<p>Proposed findings are hypotheses and are not verified. Verified findings "
                + "include evidence references and exact quote matches. Evidence is redacted at "
                + "capture; original secrets are not retained.</p><h2>Findings</h2>");
        if (model.Findings.Count == 0)
        {
            builder.Append("<p>No findings were recorded.</p>");
        }

        foreach (var finding in model.Findings)
        {
            builder.Append("<section><h3>").Append(encoder.Encode(finding.Title))
                .Append("</h3><p><strong>Status:</strong> ")
                .Append(finding.Status == FindingStatus.Verified
                    ? "Verified"
                    : "Hypothesis / not verified")
                .Append("</p><p><strong>CVSS v4:</strong> ")
                .Append(finding.CvssScore.ToString("0.0", CultureInfo.InvariantCulture))
                .Append("</p><p><strong>CWE:</strong> ")
                .Append(encoder.Encode(finding.CweId ?? "n/a"))
                .Append("</p><p><strong>Asset:</strong> ")
                .Append(encoder.Encode(finding.AffectedHost)).Append(':')
                .Append(finding.AffectedPort)
                .Append("</p><p><strong>Summary:</strong> ")
                .Append(encoder.Encode(finding.Summary))
                .Append("</p><p><strong>Original claim:</strong> ")
                .Append(encoder.Encode(finding.OriginalClaim))
                .Append("</p><p><strong>Retest:</strong> ")
                .Append(encoder.Encode(finding.LatestRetest ?? "none"))
                .Append("</p><ul>");
            foreach (var reference in finding.EvidenceReferences)
            {
                builder.Append("<li><code>").Append(encoder.Encode(reference)).Append("</code></li>");
            }

            builder.Append("</ul></section>");
        }

        builder.Append("</body></html>");
        return builder.ToString();
    }

    private static string[] MarkdownLines(ReportModel model) =>
        RenderMarkdown(model)
            .Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .ToArray();
}