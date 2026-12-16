using Trex.Application.Identity;
using Trex.Domain.Identity;

namespace Trex.Api.Identity;

public static class AccountAdminEndpoints
{
    public static void MapAccountAdminEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var group = app.MapGroup("/api/identity/accounts")
            .AddEndpointFilter(new CapabilityEndpointFilter(Capability.ManageUsers));

        group.MapGet("/", ListAsync);
        group.MapPost("/", CreateAsync);
        group.MapPut("/{id:guid}/roles", UpdateRolesAsync);
        group.MapPost("/{id:guid}/disable", DisableAsync);
        group.MapPost("/{id:guid}/enable", EnableAsync);
        group.MapPost("/{id:guid}/unlock", UnlockAsync);
        group.MapPost("/{id:guid}/reset-token", IssueResetTokenAsync);
        group.MapPost("/{id:guid}/revoke-sessions", RevokeSessionsAsync);
    }

    private static async Task<IResult> ListAsync(
        HttpContext context,
        AccountService accounts,
        CancellationToken cancellationToken)
    {
        var user = User(context);
        var items = await accounts.ListAsync(user.TenantId, cancellationToken);
        return Results.Ok(items.Select(AccountAdminMapper.ToView).ToArray());
    }

    private static async Task<IResult> CreateAsync(
        CreateAccountRequest request,
        HttpContext context,
        AccountService accounts,
        CancellationToken cancellationToken)
    {
        var user = User(context);
        if (!TryParseRoles(request.Roles, out var roles, out var rolesError))
        {
            return rolesError!;
        }

        try
        {
            var account = await accounts.CreateAsync(
                user.TenantId,
                request.Email,
                request.DisplayName,
                request.Password,
                roles,
                user.Actor,
                Guid.NewGuid().ToString("N"),
                cancellationToken);
            return Results.Created(
                $"/api/identity/accounts/{account.Id}",
                AccountAdminMapper.ToView(account));
        }
        catch (AccountAlreadyExistsException exception)
        {
            return Results.Problem(title: exception.Message, statusCode: StatusCodes.Status409Conflict);
        }
        catch (PasswordPolicyException exception)
        {
            return Results.ValidationProblem(
                exception.Errors.ToDictionary(error => "password", error => new[] { error }));
        }
        catch (ArgumentException exception)
        {
            return Results.Problem(title: exception.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    private static async Task<IResult> UpdateRolesAsync(
        Guid id,
        UpdateAccountRolesRequest request,
        HttpContext context,
        AccountService accounts,
        CancellationToken cancellationToken)
    {
        var user = User(context);
        if (!TryParseRoles(request.Roles, out var roles, out var rolesError))
        {
            return rolesError!;
        }

        try
        {
            var account = await accounts.SetRolesAsync(
                user.TenantId,
                id,
                roles,
                user.Actor,
                Guid.NewGuid().ToString("N"),
                cancellationToken);
            return Results.Ok(AccountAdminMapper.ToView(account));
        }
        catch (LastAdminException exception)
        {
            return Results.Problem(title: exception.Message, statusCode: StatusCodes.Status409Conflict);
        }
        catch (InvalidCredentialsException)
        {
            return Results.NotFound();
        }
        catch (ArgumentException exception)
        {
            return Results.Problem(title: exception.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    private static Task<IResult> DisableAsync(
        Guid id,
        HttpContext context,
        AccountService accounts,
        CancellationToken cancellationToken) =>
        MutateAsync(
            context,
            (user, correlation) => accounts.DisableAsync(
                user.TenantId, id, user.Actor, correlation, cancellationToken));

    private static Task<IResult> EnableAsync(
        Guid id,
        HttpContext context,
        AccountService accounts,
        CancellationToken cancellationToken) =>
        MutateAsync(
            context,
            (user, correlation) => accounts.EnableAsync(
                user.TenantId, id, user.Actor, correlation, cancellationToken));

    private static Task<IResult> UnlockAsync(
        Guid id,
        HttpContext context,
        AccountService accounts,
        CancellationToken cancellationToken) =>
        MutateAsync(
            context,
            (user, correlation) => accounts.UnlockAsync(
                user.TenantId, id, user.Actor, correlation, cancellationToken));

    private static async Task<IResult> IssueResetTokenAsync(
        Guid id,
        HttpContext context,
        AccountService accounts,
        CancellationToken cancellationToken)
    {
        var user = User(context);
        try
        {
            var (token, expires) = await accounts.IssuePasswordResetAsync(
                user.TenantId,
                id,
                user.Actor,
                Guid.NewGuid().ToString("N"),
                cancellationToken);
            return Results.Ok(new IssuedResetTokenView(id, token, expires));
        }
        catch (InvalidCredentialsException)
        {
            return Results.NotFound();
        }
    }

    private static async Task<IResult> RevokeSessionsAsync(
        Guid id,
        HttpContext context,
        AccountService accounts,
        CancellationToken cancellationToken)
    {
        var user = User(context);
        try
        {
            var revoked = await accounts.RevokeSessionsAsync(
                user.TenantId,
                id,
                user.Actor,
                Guid.NewGuid().ToString("N"),
                cancellationToken);
            return Results.Ok(new { revoked });
        }
        catch (InvalidCredentialsException)
        {
            return Results.NotFound();
        }
    }

    private static async Task<IResult> MutateAsync(
        HttpContext context,
        Func<AuthenticatedUser, string, Task<Domain.Identity.Account>> mutate)
    {
        var user = User(context);
        try
        {
            var account = await mutate(user, Guid.NewGuid().ToString("N"));
            return Results.Ok(AccountAdminMapper.ToView(account));
        }
        catch (LastAdminException exception)
        {
            return Results.Problem(title: exception.Message, statusCode: StatusCodes.Status409Conflict);
        }
        catch (InvalidCredentialsException)
        {
            return Results.NotFound();
        }
    }

    /// <summary>
    /// Parses role names strictly (case-insensitive, no numeric or combined values) and
    /// returns a structured validation error instead of the empty 400 a binding failure
    /// produces.
    /// </summary>
    private static bool TryParseRoles(
        IReadOnlyList<string> values,
        out HashSet<TrexRole> roles,
        out IResult? error)
    {
        roles = [];
        var known = Enum.GetNames<TrexRole>();
        var unknown = values
            .Where(value => !known.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase))
            .ToArray();
        if (unknown.Length > 0)
        {
            error = Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["roles"] =
                [
                    $"Unknown role(s): {string.Join(", ", unknown)}. Valid roles: {string.Join(", ", known)}."
                ]
            });
            return false;
        }

        roles = values.Select(value => Enum.Parse<TrexRole>(value.Trim(), ignoreCase: true)).ToHashSet();
        error = null;
        return true;
    }

    private static AuthenticatedUser User(HttpContext context) =>
        context.Items[IdentityEndpoints.UserItemKey] as AuthenticatedUser
        ?? throw new InvalidOperationException("ManageUsers filter did not establish a user.");
}