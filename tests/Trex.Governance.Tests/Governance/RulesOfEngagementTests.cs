using Trex.Domain.Audit;
using Trex.Domain.Engagements;
using Trex.Domain.Governance;
using Trex.Domain.Scope;

namespace Trex.Governance.Tests.Governance;

public sealed class RulesOfEngagementTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly string ValidHash = new('a', 64);

    [Fact]
    public void Valid_draft_records_all_required_fields()
    {
        var roe = CreateDraft();

        Assert.Equal(RoeStatus.Draft, roe.Status);
        Assert.Equal(1, roe.Version);
        Assert.Null(roe.AmendsVersion);
        Assert.Equal("Example Customer Security", roe.AuthorizingParty);
        Assert.Equal(ValidHash, roe.DocumentHash);
        Assert.Equal("UTC", roe.TimeZoneId);
        Assert.Single(roe.AllowRules);
        Assert.Single(roe.DenyRules);
        Assert.Equal([ActionClass.Passive, ActionClass.ActiveRead], roe.PermittedActionClasses);
        Assert.Single(roe.RateLimits);
        Assert.Equal(0, roe.Revision);
        Assert.Null(roe.ApprovedBy);
    }

    [Fact]
    public void Draft_authorization_is_never_valid()
    {
        var roe = CreateDraft();

        Assert.False(roe.IsValidAt(Now));
        Assert.Equal($"{roe.Id:D}:v1", roe.AuthorizationReference);
    }

    [Fact]
    public void Approval_sets_identity_time_and_makes_the_window_authoritative()
    {
        var roe = CreateDraft();

        roe.Approve("reviewer-1", AuditActorCategory.Human, Now, "corr-approve");

        Assert.Equal(RoeStatus.Approved, roe.Status);
        Assert.Equal("reviewer-1", roe.ApprovedBy);
        Assert.Equal(Now, roe.ApprovedAtUtc);
        Assert.Equal("corr-approve", roe.ApprovalCorrelationId);
        Assert.Equal(1, roe.Revision);
        Assert.True(roe.IsValidAt(Now.AddMinutes(-1)));
        Assert.True(roe.IsValidAt(Now.AddHours(1)));
        Assert.False(roe.IsValidAt(Now.AddHours(-2)));
        Assert.False(roe.IsValidAt(Now.AddHours(3)));
    }

    [Fact]
    public void Requester_cannot_approve_their_own_roe()
    {
        var roe = CreateDraft();

        Assert.Throws<SelfApprovalException>(
            () => roe.Approve("human-1", AuditActorCategory.Human, Now, "corr-approve"));
        Assert.Equal(RoeStatus.Draft, roe.Status);
    }

    [Fact]
    public void Approved_version_cannot_be_approved_or_mutated_again()
    {
        var roe = CreateDraft();
        roe.Approve("reviewer-1", AuditActorCategory.Human, Now, "corr-approve");

        Assert.Throws<InvalidRoeStateException>(
            () => roe.Approve("reviewer-2", AuditActorCategory.Human, Now, "corr-2"));

        Assert.Equal(RoeStatus.Approved, roe.Status);
        Assert.Equal("reviewer-1", roe.ApprovedBy);
        Assert.Equal(1, roe.Revision);
    }

    [Fact]
    public void Supersede_only_applies_to_approved_versions()
    {
        var draft = CreateDraft();
        Assert.Throws<InvalidRoeStateException>(() => draft.Supersede());

        draft.Approve("reviewer-1", AuditActorCategory.Human, Now, "corr-approve");
        draft.Supersede();

        Assert.Equal(RoeStatus.Superseded, draft.Status);
        Assert.False(draft.IsValidAt(Now));
        Assert.Equal(2, draft.Revision);
        Assert.Throws<InvalidRoeStateException>(() => draft.Supersede());
    }

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    public void Invalid_document_hash_is_rejected(string hash)
    {
        Assert.Throws<ArgumentException>(() => CreateDraft(documentHash: hash));
    }

    [Fact]
    public void Missing_required_authorization_fields_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => CreateDraft(authorizingParty: " "));
        Assert.Throws<ArgumentException>(() => CreateDraft(signatureMetadata: ""));
        Assert.Throws<ArgumentException>(() => CreateDraft(timeZoneId: ""));
    }

    [Fact]
    public void Unknown_time_zone_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => CreateDraft(timeZoneId: "Mars/Olympus_Mons"));
    }

    [Fact]
    public void Validity_window_must_end_after_it_starts()
    {
        Assert.Throws<ArgumentException>(
            () => CreateDraft(validFromUtc: Now, validUntilUtc: Now));
        Assert.Throws<ArgumentException>(
            () => CreateDraft(validFromUtc: Now, validUntilUtc: Now.AddMinutes(-1)));
    }

    [Fact]
    public void Expired_window_cannot_be_approved()
    {
        var roe = CreateDraft(validFromUtc: Now.AddHours(-2), validUntilUtc: Now.AddHours(-1));

        Assert.Throws<ArgumentException>(
            () => roe.Approve("reviewer-1", AuditActorCategory.Human, Now, "corr"));
    }

    [Fact]
    public void At_least_one_action_class_and_rate_limit_are_required()
    {
        Assert.Throws<ArgumentException>(() => CreateDraft(actions: []));
        Assert.Throws<ArgumentException>(() => CreateDraft(rateLimits: []));
    }

    [Fact]
    public void Duplicate_rate_limit_names_are_rejected()
    {
        var limits = new[]
        {
            RateLimit.Create("actions", 10, TimeSpan.FromMinutes(1)),
            RateLimit.Create("Actions", 20, TimeSpan.FromMinutes(5))
        };

        Assert.Throws<ArgumentException>(() => CreateDraft(rateLimits: limits));
    }

    [Fact]
    public void Allow_and_deny_lists_cannot_contradict_each_other()
    {
        var rule = ScopeRule.Create(ScopeListKind.Allow, "app.lab.example", PortRange.Create(443, 443));
        var denied = rule.WithListKind(ScopeListKind.Deny);

        Assert.Throws<ArgumentException>(() => CreateDraft(allow: [rule], deny: [denied]));
    }

    [Fact]
    public void Duplicate_scope_rules_are_rejected()
    {
        var rule = ScopeRule.Create(ScopeListKind.Allow, "app.lab.example");
        Assert.Throws<ArgumentException>(() => CreateDraft(allow: [rule, rule]));
    }

    [Fact]
    public void Invalid_scope_representations_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => ScopeRule.Create(ScopeListKind.Allow, "https://app.example"));
        Assert.Throws<ArgumentException>(() => ScopeRule.Create(ScopeListKind.Allow, "bad_domain"));
        Assert.Throws<ArgumentException>(() => ScopeRule.Create(ScopeListKind.Allow, "10.0.0.0/99"));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => ScopeRule.Create(ScopeListKind.Allow, "app.example", PortRange.Create(0, 80)));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => ScopeRule.Create(ScopeListKind.Allow, "app.example", PortRange.Create(443, 80)));
    }

    [Fact]
    public void Scope_rules_are_normalized_and_typed()
    {
        Assert.Equal("app.lab.example", ScopeRule.Create(ScopeListKind.Allow, "APP.Lab.Example.").Pattern);
        Assert.Equal(ScopeTargetType.WildcardDomain, ScopeRule.Create(ScopeListKind.Allow, "*.lab.example").TargetType);
        Assert.Equal(ScopeTargetType.IpAddress, ScopeRule.Create(ScopeListKind.Allow, "10.0.0.5").TargetType);
        Assert.Equal(ScopeTargetType.Cidr, ScopeRule.Create(ScopeListKind.Allow, "10.0.0.0/24").TargetType);
    }

    [Fact]
    public void Amendment_creates_a_new_draft_without_changing_the_approved_version()
    {
        var version1 = CreateDraft();
        version1.Approve("reviewer-1", AuditActorCategory.Human, Now, "corr-1");

        var version2 = CreateDraft(
            version: 2,
            amendsVersion: 1,
            validFromUtc: Now.AddDays(1),
            validUntilUtc: Now.AddDays(2),
            allow: [ScopeRule.Create(ScopeListKind.Allow, "new.lab.example")]);

        Assert.Equal(RoeStatus.Draft, version2.Status);
        Assert.Equal(2, version2.Version);
        Assert.Equal(1, version2.AmendsVersion);
        Assert.Equal(RoeStatus.Approved, version1.Status);
        Assert.True(version1.IsValidAt(Now));
        Assert.False(version2.IsValidAt(Now.AddDays(1)));

        version2.Approve("reviewer-2", AuditActorCategory.Human, Now, "corr-2");
        version1.Supersede();

        Assert.False(version1.IsValidAt(Now));
        Assert.True(version2.IsValidAt(Now.AddDays(1)));
        Assert.Equal("app.lab.example", version1.AllowRules[0].Pattern);
        Assert.Equal("new.lab.example", version2.AllowRules[0].Pattern);
    }

    [Fact]
    public void Engagement_start_accepts_approved_roe_and_rejects_a_draft()
    {
        var engagement = Engagement.Rehydrate(
            "tenant-a",
            Guid.NewGuid(),
            "lab",
            EngagementState.Approved,
            Now,
            Now,
            "human-1",
            2);

        var draft = CreateDraft();
        Assert.Throws<AuthorizationMissingException>(
            () => engagement.Apply(
                EngagementTransitionKind.Start,
                "human-1",
                AuditActorCategory.Human,
                Now,
                "corr-start",
                authorization: draft));

        draft.Approve("reviewer-1", AuditActorCategory.Human, Now, "corr-approve");
        engagement.Apply(
            EngagementTransitionKind.Start,
            "human-1",
            AuditActorCategory.Human,
            Now,
            "corr-start",
            authorization: draft);

        Assert.Equal(EngagementState.Running, engagement.State);
    }

    internal static RulesOfEngagement CreateDraft(
        int version = 1,
        int? amendsVersion = null,
        string authorizingParty = "Example Customer Security",
        string? documentHash = null,
        string signatureMetadata = "signed by Example Customer Security; sha256-with-rsa; signature-id=123",
        DateTimeOffset? validFromUtc = null,
        DateTimeOffset? validUntilUtc = null,
        string timeZoneId = "UTC",
        IReadOnlyList<ScopeRule>? allow = null,
        IReadOnlyList<ScopeRule>? deny = null,
        IReadOnlyList<ActionClass>? actions = null,
        IReadOnlyList<RateLimit>? rateLimits = null) =>
        RulesOfEngagement.CreateDraft(
            "tenant-a",
            Guid.NewGuid(),
            version,
            amendsVersion,
            authorizingParty,
            documentHash ?? ValidHash,
            signatureMetadata,
            validFromUtc ?? Now.AddHours(-1),
            validUntilUtc ?? Now.AddHours(2),
            timeZoneId,
            allow ?? [ScopeRule.Create(ScopeListKind.Allow, "app.lab.example", PortRange.Create(443, 443))],
            deny ?? [ScopeRule.Create(ScopeListKind.Deny, "admin.lab.example")],
            actions ?? [ActionClass.Passive, ActionClass.ActiveRead],
            rateLimits ?? [RateLimit.Create("actions", 30, TimeSpan.FromMinutes(1))],
            "human-1",
            Now,
            Guid.NewGuid());
}