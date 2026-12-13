using System.Security.Cryptography;
using System.Text;

namespace Trex.Application.Identity;

public enum PasswordVerificationResult
{
    Failed,
    Success,
    SuccessRehashNeeded
}

/// <summary>
/// Versioned PBKDF2-HMAC-SHA256 password hashing. The encoded value is self-describing so
/// iteration counts can be raised later without breaking existing accounts.
/// </summary>
public static class PasswordHasher
{
    public const int DefaultIterations = 210_000;
    private const int SaltBytes = 16;
    private const int KeyBytes = 32;
    private const string Algorithm = "pbkdf2-sha256";

    public static string Hash(string password, int iterations = DefaultIterations)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        if (iterations is < 1_000 or > 1_000_000)
        {
            throw new ArgumentOutOfRangeException(nameof(iterations));
        }

        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var key = Rfc2898DeriveBytes.Pbkdf2(
            password, salt, iterations, HashAlgorithmName.SHA256, KeyBytes);
        return $"{Algorithm}${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(key)}";
    }

    public static PasswordVerificationResult Verify(string password, string encoded)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrWhiteSpace(encoded))
        {
            return PasswordVerificationResult.Failed;
        }

        var parts = encoded.Split('$');
        if (parts.Length != 4 || !string.Equals(parts[0], Algorithm, StringComparison.Ordinal))
        {
            return PasswordVerificationResult.Failed;
        }

        if (!int.TryParse(parts[1], out var iterations) || iterations is < 1_000 or > 1_000_000)
        {
            return PasswordVerificationResult.Failed;
        }

        byte[] salt;
        byte[] expected;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expected = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return PasswordVerificationResult.Failed;
        }

        if (salt.Length is < 8 or > 64 || expected.Length is < 16 or > 64)
        {
            return PasswordVerificationResult.Failed;
        }

        var actual = Rfc2898DeriveBytes.Pbkdf2(
            password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
        if (!CryptographicOperations.FixedTimeEquals(actual, expected))
        {
            return PasswordVerificationResult.Failed;
        }

        return iterations < DefaultIterations
            ? PasswordVerificationResult.SuccessRehashNeeded
            : PasswordVerificationResult.Success;
    }
}

public sealed record PasswordPolicyResult(bool IsValid, IReadOnlyList<string> Errors);

public static class PasswordPolicy
{
    private static readonly string[] CommonPasswords =
    [
        "password", "password1", "password123", "letmein", "letmein12345",
        "qwerty", "qwerty12345", "admin", "admin12345", "welcome", "welcome12345",
        "trex", "trextrex", "changeme", "changeme12345"
    ];

    public static PasswordPolicyResult Validate(string password, string email, string displayName)
    {
        var errors = new List<string>();
        if (string.IsNullOrEmpty(password) || password.Length < 12)
        {
            errors.Add("Password must be at least 12 characters.");
        }

        if (password?.Length > 128)
        {
            errors.Add("Password must be at most 128 characters.");
        }

        if (password is { Length: > 0 })
        {
            var classes = 0;
            if (password.Any(char.IsLower))
            {
                classes++;
            }

            if (password.Any(char.IsUpper))
            {
                classes++;
            }

            if (password.Any(char.IsDigit))
            {
                classes++;
            }

            if (password.Any(character => !char.IsLetterOrDigit(character)))
            {
                classes++;
            }

            if (classes < 3)
            {
                errors.Add("Password must use at least three of lowercase, uppercase, digit, and symbol.");
            }

            var normalized = password.ToLowerInvariant();
            var emailLocal = email.Split('@')[0].Trim().ToLowerInvariant();
            if (emailLocal.Length >= 3 && normalized.Contains(emailLocal, StringComparison.Ordinal))
            {
                errors.Add("Password must not contain the email name.");
            }

            var display = displayName.Trim().ToLowerInvariant();
            if (display.Length >= 3 && normalized.Contains(display, StringComparison.Ordinal))
            {
                errors.Add("Password must not contain the display name.");
            }

            if (CommonPasswords.Contains(normalized, StringComparer.Ordinal))
            {
                errors.Add("Password is too common.");
            }
        }

        return new PasswordPolicyResult(errors.Count == 0, errors);
    }
}