using Trex.Domain.Evidence;
using Trex.Domain.Findings;

namespace Trex.Infrastructure.Tests.Findings;

public sealed class FindingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 15, 0, 0, TimeSpan.Zero);
    private const string Vector =
        "CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:H/VI:H/VA:H/SC:N/SI:N/SA:N";

    [Fact]
    public void A_new_finding_is_proposed_with_an_agent_severity_and_original_claim()
    {
        var finding = Create();

        Assert.Equal(FindingStatus.Proposed, finding.Status);
        Assert.Equal(FindingSeveritySource.AgentProposed, finding.SeveritySource);
        Assert.Equal("The target reflects unsanitized input.", finding.OriginalClaim);
        Assert.Empty(finding.Evidence);
    }

    [Fact]
    public void Verification_requires_human_severity_review()
    {
        var finding = Create();

        Assert.Throws<FindingVerificationException>(
            () => finding.Verify(Proof(), "reviewer", Now));
    }

    [Fact]
    public void Verification_appends_evidence_and_preserves_the_original_claim()
    {
        var finding = Create();
        finding.ReviewSeverity(Vector, 9.1m, "severity-reviewer", Now);
        var proof = Proof();

        finding.Verify(proof, "verifier", Now.AddMinutes(1));

        Assert.Equal(FindingStatus.Verified, finding.Status);
        Assert.Equal("verifier", finding.VerifiedBy);
        Assert.Equal("The target reflects unsanitized input.", finding.OriginalClaim);
        Assert.Single(finding.Evidence);
        Assert.Equal(ProofEvidenceId, finding.Evidence[0].EvidenceId);
        Assert.Equal(2, finding.Revision);
    }

    [Fact]
    public void A_verified_finding_cannot_be_verified_again()
    {
        var finding = Create();
        finding.ReviewSeverity(Vector, 9.1m, "severity-reviewer", Now);
        finding.Verify(Proof(), "verifier", Now);

        Assert.Throws<FindingVerificationException>(
            () => finding.Verify(Proof(), "verifier", Now));
    }

    [Theory]
    [InlineData("CVSS:3.1/AV:N")]
    [InlineData("CVSS:4.0/AV:N/AC:L")]
    [InlineData("CVSS:4.0/")]
    public void Invalid_cvss_vectors_are_rejected(string vector)
    {
        Assert.Throws<ArgumentException>(() => Finding.Create(
            Guid.NewGuid(), "tenant-a", Guid.NewGuid(), "title", "summary", vector, 5.0m,
            null, "app.lab", 443, FindingSourceKind.AgentProposal, "worker-1", "creator", Now));
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(10.1)]
    public void Out_of_range_scores_are_rejected(decimal score)
    {
        Assert.ThrowsAny<ArgumentException>(() => Finding.Create(
            Guid.NewGuid(), "tenant-a", Guid.NewGuid(), "title", "summary", Vector, score,
            null, "app.lab", 443, FindingSourceKind.AgentProposal, "worker-1", "creator", Now));
    }

    [Theory]
    [InlineData("CWE-79")]
    [InlineData("cwe-89")]
    public void Cwe_ids_are_normalized(string cwe)
    {
        var finding = Finding.Create(
            Guid.NewGuid(), "tenant-a", Guid.NewGuid(), "title", "summary", Vector, 5.0m,
            cwe, "app.lab", 443, FindingSourceKind.AgentProposal, "worker-1", "creator", Now);

        Assert.StartsWith("CWE-", finding.CweId, StringComparison.Ordinal);
    }

    [Fact]
    public void Malformed_cwe_ids_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => Finding.Create(
            Guid.NewGuid(), "tenant-a", Guid.NewGuid(), "title", "summary", Vector, 5.0m,
            "CWE-abc", "app.lab", 443, FindingSourceKind.AgentProposal, "worker-1", "creator", Now));
    }

    [Theory]
    [InlineData("short")]
    [InlineData("        ")]
    public void Quotes_must_be_meaningful(string quote)
    {
        Assert.Throws<ArgumentException>(() => FindingEvidenceReference.Create(
            ProofEvidenceId, EvidenceDirection.Response, new string('a', 64), quote));
    }

    private static readonly Guid ProofEvidenceId = Guid.Parse("77777777-7777-7777-7777-777777777777");

    private static Finding Create() => Finding.Create(
        Guid.NewGuid(),
        "tenant-a",
        Guid.Parse("88888888-8888-8888-8888-888888888888"),
        "Reflected input",
        "The target reflects unsanitized input.",
        Vector,
        7.5m,
        "CWE-79",
        "app.lab.example",
        443,
        FindingSourceKind.AgentProposal,
        "worker-1",
        "creator",
        Now);

    private static FindingEvidenceProof Proof() => new(
        ProofEvidenceId,
        EvidenceDirection.Response,
        new string('a', 64),
        "<script>alert(1)</script>",
        Now);
}