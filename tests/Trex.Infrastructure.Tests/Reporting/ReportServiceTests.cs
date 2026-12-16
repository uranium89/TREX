using System.Text;

using Trex.Application.Engagements;
using Trex.Application.Findings;
using Trex.Application.Governance;
using Trex.Application.Identity;
using Trex.Application.Reporting;
using Trex.Application.Time;
using Trex.Domain.Engagements;
using Trex.Domain.Evidence;
using Trex.Domain.Findings;
using Trex.Domain.Governance;
using Trex.Domain.Identity;
using Trex.Infrastructure.Reporting;
namespace Trex.Infrastructure.Tests.Reporting;

public sealed class ReportServiceTests
{
    private static readonly Guid EngagementId = Guid.Parse("34343434-3434-3434-3434-343434343434");
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 1, 0, 0, TimeSpan.Zero);
    private static readonly AuthenticatedUser Admin =
        AuthenticatedUser.Create("admin-1", "tenant-a", [TrexRole.Admin]);

    [Fact]
    public void Markdown_distinguishes_verified_and_proposed_and_includes_references()
    {
        var markdown = ReportService.RenderMarkdown(Model());

        Assert.Contains("Verified", markdown, StringComparison.Ordinal);
        Assert.Contains("Hypothesis / not verified", markdown, StringComparison.Ordinal);
        Assert.Contains("evidence:", markdown, StringComparison.Ordinal);
        Assert.Contains("Fixed", markdown, StringComparison.Ordinal);
        Assert.Contains("allow app.lab.example", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public void Html_escapes_untrusted_content()
    {
        var model = Model() with
        {
            EngagementName = "<script>alert(1)</script>",
            Findings =
            [
                Model().Findings[0] with { Title = "<img src=x onerror=alert(1)>" }
            ]
        };

        var html = ReportService.RenderHtml(model);

        Assert.DoesNotContain("<script>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<img", html, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Markdown_neutralizes_injected_structure_in_untrusted_fields()
    {
        var model = Model() with
        {
            Findings =
            [
                Model().Findings[0] with
                {
                    Title = "Title\n## Injected heading",
                    Summary = "line one\n## Injected summary heading",
                    OriginalClaim = "claim\r\n# Another",
                    AffectedHost = "app.lab.example\n- injected list item"
                }
            ]
        };

        var markdown = ReportService.RenderMarkdown(model);
        var lines = markdown.Split('\n');

        Assert.DoesNotContain(lines, line => line.StartsWith("## Injected", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.StartsWith("# Another", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.StartsWith("- injected", StringComparison.Ordinal));
        Assert.Contains("### Title \\#\\# Injected heading", markdown, StringComparison.Ordinal);
        Assert.Contains(lines, line =>
            line.Contains("## Injected summary heading", StringComparison.Ordinal)
            && line.StartsWith("  > ", StringComparison.Ordinal));
    }

    [Fact]
    public void Pdf_is_valid_and_contains_report_text()
    {
        var pdf = new SimplePdfRenderer().Render("Report", ["hello", "world"]);
        var text = Encoding.ASCII.GetString(pdf);

        Assert.StartsWith("%PDF-1.4", text, StringComparison.Ordinal);
        Assert.Contains("/Type /Page", text, StringComparison.Ordinal);
        Assert.Contains("(hello) Tj", text, StringComparison.Ordinal);
        Assert.Contains("%%EOF", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task All_formats_are_generated_for_an_authorized_user()
    {
        var service = CreateService();
        foreach (var format in Enum.GetValues<ReportFormat>())
        {
            var document = await service.GenerateAsync(Admin, "tenant-a", EngagementId, format);
            Assert.NotEmpty(document.Content);
            Assert.NotEmpty(document.FileName);
            if (format == ReportFormat.Pdf)
            {
                Assert.Equal("application/pdf", document.ContentType);
                Assert.StartsWith("%PDF", Encoding.ASCII.GetString(document.Content), StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task Cross_tenant_report_generation_is_denied()
    {
        var service = CreateService();
        var other = AuthenticatedUser.Create("admin-2", "tenant-b", [TrexRole.Admin]);

        await Assert.ThrowsAsync<AuthorizationDeniedException>(
            () => service.GenerateAsync(other, "tenant-a", EngagementId, ReportFormat.Markdown));
    }

    [Fact]
    public async Task An_empty_report_is_valid()
    {
        var service = CreateService(includeFindings: false);
        var document = await service.GenerateAsync(
            Admin, "tenant-a", EngagementId, ReportFormat.Markdown);
        var text = Encoding.UTF8.GetString(document.Content);

        Assert.Contains("No findings were recorded.", text, StringComparison.Ordinal);
    }

    private static ReportService CreateService(bool includeFindings = true)
    {
        var clock = new FixedClock();
        return new ReportService(
            new FakeEngagementRepository(),
            new FakeRoeRepository(),
            new FakeFindingRepository(includeFindings),
            new RbacAuthorizationService(),
            new SimplePdfRenderer(),
            clock);
    }

    private static ReportModel Model() => new(
        EngagementId,
        "Customer web app",
        EngagementState.Completed,
        Now.AddDays(-10),
        Now,
        "roe:1",
        Now.AddDays(-20),
        Now.AddDays(20),
        ["allow app.lab.example"],
        [
            new ReportFinding(
                "Reflected input", "Input is reflected.", "Input is reflected.",
                FindingStatus.Verified, 9.1m, "CWE-79", "app.lab.example", 443,
                ["evidence:11111111-1111-1111-1111-111111111111:Response"], "Fixed"),
            new ReportFinding(
                "Hypothesis", "Maybe an issue.", "Maybe an issue.",
                FindingStatus.Proposed, 5.0m, null, "app.lab.example", 443, [], null)
        ]);

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class FakeEngagementRepository : IEngagementRepository
    {
        private readonly Engagement _engagement = Engagement.Rehydrate(
            "tenant-a", EngagementId, "Customer web app", EngagementState.Completed,
            Now.AddDays(-10), Now.AddDays(-1), "operator-1", 3);

        public Task<Engagement?> FindAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<Engagement?>(
                tenantId == "tenant-a" && engagementId == EngagementId ? _engagement : null);

        public Task<IReadOnlyList<Engagement>> ListAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Engagement>>([_engagement]);

        public Task AddAsync(Engagement engagement, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task SaveAsync(
            Engagement engagement, long expectedVersion, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeRoeRepository : IRoeRepository
    {
        public Task<RulesOfEngagement?> FindAsync(
            string tenantId, Guid engagementId, int version,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<RulesOfEngagement?>(null);

        public Task<RulesOfEngagement?> FindLatestAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<RulesOfEngagement?>(null);

        public Task<RulesOfEngagement?> FindCurrentApprovedAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<RulesOfEngagement?>(null);

        public Task<IReadOnlyList<RulesOfEngagement>> ListAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RulesOfEngagement>>([]);

        public Task AddAsync(RulesOfEngagement roe, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task SaveAsync(
            RulesOfEngagement roe, long expectedRevision, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeFindingRepository(bool includeFindings) : IFindingRepository
    {
        public Task AddAsync(Finding finding, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Finding?> FindAsync(
            string tenantId, Guid findingId, CancellationToken cancellationToken = default) =>
            Task.FromResult<Finding?>(null);

        public Task SaveAsync(
            Finding finding, long expectedRevision, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task AddTransitionAsync(
            FindingTransition transition, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<Finding>> ListForEngagementAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default)
        {
            if (!includeFindings)
            {
                return Task.FromResult<IReadOnlyList<Finding>>([]);
            }

            var verified = Finding.Create(
                Guid.Parse("56565656-5656-5656-5656-565656565656"), tenantId, engagementId,
                "Reflected input", "Input is reflected.",
                "CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:H/VI:H/VA:H/SC:N/SI:N/SA:N",
                9.1m, "CWE-79", "app.lab.example", 443,
                FindingSourceKind.AgentProposal, "worker-1", "creator", Now);
            verified.ReviewSeverity(
                "CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:H/VI:H/VA:H/SC:N/SI:N/SA:N",
                9.1m, "reviewer", Now);
            verified.Verify(
                new FindingEvidenceProof(
                    Guid.Parse("11111111-1111-1111-1111-111111111111"),
                    EvidenceDirection.Response, new string('a', 64), "evidence quote", Now),
                "verifier", Now);
            var proposed = Finding.Create(
                Guid.Parse("78787878-7878-7878-7878-787878787878"), tenantId, engagementId,
                "Hypothesis", "Maybe an issue.",
                "CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:H/VI:H/VA:H/SC:N/SI:N/SA:N",
                5.0m, null, "app.lab.example", 443,
                FindingSourceKind.AgentProposal, "worker-1", "creator", Now);
            return Task.FromResult<IReadOnlyList<Finding>>([verified, proposed]);
        }

        public Task<IReadOnlyList<FindingTransition>> ListTransitionsAsync(
            string tenantId, Guid findingId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<FindingTransition>>([]);

        public Task AddRetestAsync(
            FindingRetest retest, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<FindingRetest>> ListRetestsAsync(
            string tenantId, Guid findingId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<FindingRetest>>(
                findingId == Guid.Parse("56565656-5656-5656-5656-565656565656")
                    ? [
                        FindingRetest.Create(
                            Guid.NewGuid(), tenantId, findingId, FindingRetestResult.Fixed,
                            Now, "roe:1", "http-probe", 3, "operator-1", null,
                            FindingEvidenceReference.Create(
                                Guid.NewGuid(), EvidenceDirection.Response,
                                new string('b', 64), "retest quote"))
                    ]
                    : []);
    }
}