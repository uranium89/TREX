using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using Trex.Application.Engagements;
using Trex.Application.Findings;
using Trex.Application.Identity;
using Trex.Application.Time;
using Trex.Domain.Findings;

namespace Trex.Application.Export;

public sealed record ExportDocument(string FileName, string ContentType, byte[] Content);

public static class ExportOpenApi
{
    public const string Json = """
{
  "openapi": "3.0.3",
  "info": { "title": "TREX export API", "version": "1.0.0" },
  "paths": {
    "/api/export/findings/{engagementId}": {
      "get": {
        "summary": "Export findings as versioned JSON or SARIF 2.1.0",
        "parameters": [
          { "name": "engagementId", "in": "path", "required": true, "schema": { "type": "string", "format": "uuid" } },
          { "name": "format", "in": "query", "schema": { "type": "string", "enum": ["json", "sarif"], "default": "json" } }
        ],
        "responses": {
          "200": { "description": "Export document" },
          "401": { "description": "Authentication required" },
          "403": { "description": "Export capability or tenant mismatch" },
          "404": { "description": "Engagement not found in the caller's tenant" }
        },
        "security": [ { "sessionCookie": [] } ]
      }
    }
  },
  "components": {
    "securitySchemes": {
      "sessionCookie": { "type": "apiKey", "in": "cookie", "name": "trex_session" }
    }
  }
}
""";
}

/// <summary>
/// Stable machine-readable finding exports. SARIF 2.1.0 and versioned JSON preserve status,
/// severity, CWE, asset, provenance, and evidence references; proposed findings are never
/// marked verified.
/// </summary>
public sealed class FindingExportService
{
    public const string JsonSchemaVersion = "1.0";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = false
    };

    private readonly IFindingRepository _findings;
    private readonly IEngagementRepository _engagements;
    private readonly IAuthorizationService _authorization;
    private readonly IClock _clock;
    private readonly ITenantContext? _tenant;

    public FindingExportService(
        IFindingRepository findings,
        IEngagementRepository engagements,
        IAuthorizationService authorization,
        IClock clock,
        ITenantContext? tenant = null)
    {
        _findings = findings ?? throw new ArgumentNullException(nameof(findings));
        _engagements = engagements ?? throw new ArgumentNullException(nameof(engagements));
        _authorization = authorization ?? throw new ArgumentNullException(nameof(authorization));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _tenant = tenant;
    }

    public async Task<ExportDocument> ExportJsonAsync(
        AuthenticatedUser user,
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var findings = await LoadAsync(user, tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);
        var document = new
        {
            schemaVersion = JsonSchemaVersion,
            generatedAtUtc = _clock.UtcNow,
            engagementId,
            findings = findings.Select(finding => new
            {
                id = finding.Id,
                title = finding.Title,
                summary = finding.Summary,
                originalClaim = finding.OriginalClaim,
                status = finding.Status.ToString(),
                verified = finding.Status == FindingStatus.Verified,
                severity = new { score = finding.CvssScore, vector = finding.CvssV4Vector },
                cwe = finding.CweId,
                asset = new { host = finding.AffectedHost, port = finding.AffectedPort },
                source = finding.SourceKind.ToString(),
                evidenceReferences = finding.Evidence.Select(reference =>
                    $"evidence:{reference.EvidenceId:D}:{reference.Direction}").ToArray(),
                retests = Array.Empty<object>()
            })
        };
        return new ExportDocument(
            $"trex-findings-{engagementId:D}.json",
            "application/json; charset=utf-8",
            JsonSerializer.SerializeToUtf8Bytes(document, JsonOptions));
    }

    public async Task<ExportDocument> ExportSarifAsync(
        AuthenticatedUser user,
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var findings = await LoadAsync(user, tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);
        var rules = findings
            .Where(finding => finding.CweId is not null)
            .Select(finding => finding.CweId!)
            .Distinct(StringComparer.Ordinal)
            .Select(cwe => new
            {
                id = cwe,
                name = cwe,
                shortDescription = new { text = cwe }
            })
            .ToArray();
        var results = findings.Select(finding => new
        {
            ruleId = finding.CweId ?? "TREX",
            level = finding.Status != FindingStatus.Verified
                ? "note"
                : finding.CvssScore >= 7m ? "error" : "warning",
            message = new { text = finding.Title },
            locations = new[]
            {
                new
                {
                    physicalLocation = new
                    {
                        artifactLocation = new
                        {
                            uri = new UriBuilder(
                                Uri.UriSchemeHttps,
                                finding.AffectedHost,
                                finding.AffectedPort).Uri.ToString()
                        }
                    }
                }
            },
            properties = new
            {
                status = finding.Status.ToString(),
                verified = finding.Status == FindingStatus.Verified,
                cvssScore = finding.CvssScore,
                cwe = finding.CweId,
                originalClaim = finding.OriginalClaim,
                evidenceReferences = finding.Evidence.Select(reference =>
                    $"evidence:{reference.EvidenceId:D}:{reference.Direction}").ToArray()
            }
        }).ToArray();
        var sarif = new
        {
            version = "2.1.0",
            schema = "https://json.schemastore.org/sarif-2.1.0.json",
            runs = new[]
            {
                new
                {
                    tool = new { driver = new { name = "TREX", version = "0.1.0", rules } },
                    results
                }
            }
        };
        return new ExportDocument(
            $"trex-findings-{engagementId:D}.sarif",
            "application/sarif+json; charset=utf-8",
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(sarif, JsonOptions)));
    }

    private async Task<IReadOnlyList<Finding>> LoadAsync(
        AuthenticatedUser user,
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        _authorization.EnsureTenant(user, tenantId);
        _authorization.EnsurePermission(user, Capability.ExportEvidence);
        TenantGuard.Ensure(_tenant, tenantId);
        _ = await _engagements
            .FindAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new EngagementNotFoundException(tenantId, engagementId);
        return await _findings
            .ListForEngagementAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);
    }
}