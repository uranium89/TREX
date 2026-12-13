using Trex.Application.Identity;

namespace Trex.Governance.Tests.Identity;

public sealed class PasswordHasherTests
{
    [Fact]
    public void Correct_password_verifies_and_wrong_password_fails()
    {
        var encoded = PasswordHasher.Hash("Correct-Horse-Battery-9!");

        Assert.Equal(
            PasswordVerificationResult.Success,
            PasswordHasher.Verify("Correct-Horse-Battery-9!", encoded));
        Assert.Equal(
            PasswordVerificationResult.Failed,
            PasswordHasher.Verify("wrong-password", encoded));
    }

    [Fact]
    public void Same_password_hashes_differ_because_salts_are_random()
    {
        var first = PasswordHasher.Hash("Correct-Horse-Battery-9!");
        var second = PasswordHasher.Hash("Correct-Horse-Battery-9!");

        Assert.NotEqual(first, second);
        Assert.Equal(PasswordVerificationResult.Success, PasswordHasher.Verify("Correct-Horse-Battery-9!", second));
    }

    [Fact]
    public void Malformed_hashes_fail_without_throwing()
    {
        Assert.Equal(PasswordVerificationResult.Failed, PasswordHasher.Verify("x", "not-a-hash"));
        Assert.Equal(PasswordVerificationResult.Failed, PasswordHasher.Verify("x", "pbkdf2-sha256$abc$c2FsdA==$aGFzaA=="));
        Assert.Equal(PasswordVerificationResult.Failed, PasswordHasher.Verify("x", "pbkdf2-sha256$210000$%%%$aGFzaA=="));
        Assert.Equal(PasswordVerificationResult.Failed, PasswordHasher.Verify("x", "unknown$1000$c2FsdA==$aGFzaA=="));
    }

    [Fact]
    public void Lower_iteration_hash_reports_rehash_needed()
    {
        var encoded = PasswordHasher.Hash("Correct-Horse-Battery-9!", 1_000);

        Assert.Equal(
            PasswordVerificationResult.SuccessRehashNeeded,
            PasswordHasher.Verify("Correct-Horse-Battery-9!", encoded));
    }
}