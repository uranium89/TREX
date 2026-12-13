namespace Trex.Application.Identity;

public sealed class InvalidCredentialsException()
    : Exception("Invalid email or password.");

public sealed class PasswordPolicyException(IReadOnlyList<string> errors)
    : Exception("Password does not satisfy the policy.")
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

public sealed class AccountAlreadyExistsException()
    : Exception("An account with that email already exists.");
public sealed class InvalidResetTokenException()
    : Exception("The reset token is invalid or expired.");

public sealed class LastAdminException()
    : Exception("The last administrator for this tenant cannot be removed or disabled.");