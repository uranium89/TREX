using Trex.Application.Engagements;
using Trex.Application.Governance.Contracts;
using Trex.Application.Graph;
using Trex.Application.Persistence;
using Trex.Application.Time;
using Trex.Application.Tools;
using Trex.Domain.Governance;
using Trex.Domain.Graph;
using Trex.Domain.Scope;

namespace Trex.Application.Governance;

/// <summary>
/// Stages a URL-driven web assessment: one Draft engagement, one tightly scoped Draft RoE, a
/// safe default action policy, the initial target asset/goal, and the normalized target URL.
/// Nothing is approved or started here; a second authorized reviewer must still approve both
/// the RoE and the engagement before any assessment action can run.
/// </summary>
public sealed class UrlEngagementSetupService
{
    public const string TargetAssetSource = "url-engagement-setup";
    public const string DefaultRateLimitName = "web-requests";

    private readonly EngagementService _engagements;
    private readonly TemplateService _templates;
    private readonly RoeService _roe;
    private readonly ActionPolicyService _policies;
    private readonly IGraphRepository _graph;
    private readonly IEngagementWorkspaceService _workspace;
    private readonly WebToolSeederService _webTools;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IClock _clock;

    public UrlEngagementSetupService(
        EngagementService engagements,
        TemplateService templates,
        RoeService roe,
        ActionPolicyService policies,
        IGraphRepository graph,
        IEngagementWorkspaceService workspace,
        WebToolSeederService webTools,
        IUnitOfWork unitOfWork,
        IClock clock)
    {
        _engagements = engagements ?? throw new ArgumentNullException(nameof(engagements));
        _templates = templates ?? throw new ArgumentNullException(nameof(templates));
        _roe = roe ?? throw new ArgumentNullException(nameof(roe));
        _policies = policies ?? throw new ArgumentNullException(nameof(policies));
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        _webTools = webTools ?? throw new ArgumentNullException(nameof(webTools));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<UrlEngagementSetupResponse> CreateFromUrlAsync(
        string tenantId,
        ActorContext actor,
        CreateUrlEngagementRequest request,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        ArgumentNullException.ThrowIfNull(actor, nameof(actor));
        ArgumentNullException.ThrowIfNull(request, nameof(request));
        if (!Enum.IsDefined(request.Profile))
        {
            throw new ArgumentException("Unknown web assessment profile.", nameof(request));
        }

        var target = WebTargetUrl.Parse(request.TargetUrl);
        var targetRule = ScopeRule.Create(ScopeListKind.Allow, target.Host);
        var portRange = PortRange.Create(target.Port, target.Port);
        var engagementName = string.IsNullOrWhiteSpace(request.Name)
            ? $"Web assessment: {target.Host}:{target.Port}"
            : request.Name.Trim();

        await using var transaction = await _unitOfWork
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        var engagement = request.TemplateId is null
            ? await _engagements.CreateAsync(
                tenantId, engagementName, actor, correlationId, cancellationToken).ConfigureAwait(false)
            : await _templates.StartEngagementAsync(
                tenantId,
                request.TemplateId.Value,
                engagementName,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);

        var allowRules = new List<ScopeRule>
        {
            ScopeRule.Create(ScopeListKind.Allow, target.Host, portRange)
        };
        if (request.IncludeSubdomains && targetRule.TargetType == ScopeTargetType.Domain)
        {
            allowRules.Add(ScopeRule.Create(
                ScopeListKind.Allow, $"*.{target.Host}", portRange));
        }

        var permittedActions = request.Profile == WebAssessmentProfile.PassiveRecon
            ? new[] { ActionClass.Passive }
            : new[] { ActionClass.Passive, ActionClass.ActiveRead };

        var roe = await _roe.CreateDraftAsync(
            tenantId,
            engagement.Id,
            new RoeContent
            {
                AuthorizingParty = request.AuthorizingParty,
                DocumentHash = request.DocumentHash,
                SignatureMetadata = request.SignatureMetadata,
                ValidFromUtc = request.ValidFromUtc,
                ValidUntilUtc = request.ValidUntilUtc,
                TimeZoneId = request.TimeZoneId,
                AllowRules = allowRules,
                DenyRules = [],
                PermittedActionClasses = permittedActions,
                RateLimits = [RateLimit.Create(DefaultRateLimitName, 60, TimeSpan.FromSeconds(60))]
            },
            actor,
            correlationId,
            cancellationToken).ConfigureAwait(false);

        await _webTools
            .AllowDefaultsForEngagementAsync(
                tenantId, engagement.Id, roe, actor, correlationId, cancellationToken)
            .ConfigureAwait(false);

        var policy = await _policies.ConfigureAsync(
            tenantId,
            engagement.Id,
            new Dictionary<ActionClass, ApprovalMode>
            {
                [ActionClass.Passive] = ApprovalMode.AutoAllow,
                [ActionClass.ActiveRead] = request.Profile == WebAssessmentProfile.StandardWebAssessment
                    ? ApprovalMode.AutoAllow
                    : ApprovalMode.Forbid,
                [ActionClass.ActiveIntrusive] = ApprovalMode.RequireApproval,
                [ActionClass.Destructive] = ApprovalMode.Forbid
            },
            actor,
            correlationId,
            cancellationToken).ConfigureAwait(false);

        var now = _clock.UtcNow;
        var assetType = targetRule.TargetType == ScopeTargetType.IpAddress
            ? AssetType.IpAddress
            : AssetType.Host;
        await _graph.AddAssetAsync(
            Asset.Create(
                tenantId,
                engagement.Id,
                assetType,
                target.Host,
                TargetAssetSource,
                target.NormalizedOrigin,
                now),
            cancellationToken).ConfigureAwait(false);
        await _graph.UpsertNodeAsync(
            ExplorationNode.Create(
                tenantId,
                engagement.Id,
                ExplorationNodeType.Goal,
                $"web-target:{target.NormalizedUrl}",
                $"Assess {target.NormalizedUrl}",
                ExplorationCoverage.Unexplored,
                target.NormalizedOrigin,
                now),
            cancellationToken).ConfigureAwait(false);

        var workspaceRow = await _workspace.AttachTargetUrlAsync(
            tenantId, engagement.Id, target.NormalizedUrl, cancellationToken).ConfigureAwait(false);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        return new UrlEngagementSetupResponse(
            workspaceRow,
            ToSummary(roe),
            new ActionPolicySummary(
                policy.Version, policy.UpdatedBy, policy.UpdatedAtUtc, policy.Modes),
            target.NormalizedUrl,
            target.Host,
            target.Port,
            "A second authorized reviewer must approve the Rules of Engagement and the engagement before the assessment can start.");
    }

    private static RoeSummary ToSummary(RulesOfEngagement roe) => new(
        roe.Id,
        roe.Version,
        roe.AmendsVersion,
        roe.Status,
        roe.AuthorizingParty,
        roe.ValidFromUtc,
        roe.ValidUntilUtc,
        roe.TimeZoneId,
        roe.AllowRules.Select(Describe).ToArray(),
        roe.DenyRules.Select(Describe).ToArray(),
        roe.PermittedActionClasses,
        roe.RateLimits
            .Select(limit => new RateLimitSummary(limit.Name, limit.MaxActions, limit.Window))
            .ToArray(),
        roe.CreatedBy,
        roe.ApprovedBy,
        roe.ApprovedAtUtc,
        roe.CreatedAtUtc);

    private static string Describe(ScopeRule rule) =>
        rule.Ports is null ? rule.Pattern : $"{rule.Pattern}:{rule.Ports.Value}";
}