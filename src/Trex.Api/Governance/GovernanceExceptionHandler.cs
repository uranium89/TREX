using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Governance;
using Trex.Domain.Engagements;
using Trex.Domain.Governance;

namespace Trex.Api.Governance;

/// <summary>Maps expected governance failures to stable HTTP status codes.</summary>
internal sealed class GovernanceExceptionHandler(ILogger<GovernanceExceptionHandler> logger)
    : IExceptionHandler
{
    private static readonly Action<ILogger, string, Exception?> LogGovernanceFailure =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(1, "GovernanceRequestFailed"),
            "Governance request failed with {ExceptionType}.");

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var status = MapStatus(exception);
        if (status is null)
        {
            return false;
        }

        LogGovernanceFailure(logger, exception.GetType().Name, null);

        var problem = new ProblemDetails
        {
            Status = status,
            Title = status switch
            {
                400 => "Invalid request.",
                403 => "The caller is not authorized for this action.",
                404 => "The requested record was not found.",
                409 => "The requested state change is not allowed.",
                503 => "A safety-critical dependency is unavailable.",
                _ => "The request failed."
            },
            Detail = exception.Message
        };

        httpContext.Response.StatusCode = status.Value;
        await httpContext.Response
            .WriteAsJsonAsync(problem, cancellationToken)
            .ConfigureAwait(false);
        return true;
    }

    private static int? MapStatus(Exception exception) => exception switch
    {
        AuditWriteFailedException => StatusCodes.Status503ServiceUnavailable,
        Trex.Domain.Findings.FindingVerificationException => StatusCodes.Status409Conflict,
        Trex.Application.Findings.RetestAuthorizationException => StatusCodes.Status403Forbidden,
        Trex.Application.Evidence.EvidenceReadException => StatusCodes.Status503ServiceUnavailable,
        Trex.Application.Archive.ArchiveBlockedException => StatusCodes.Status409Conflict,
        Trex.Application.Archive.ArchiveIntegrityException => StatusCodes.Status422UnprocessableEntity,
        Trex.Application.Identity.AuthorizationDeniedException => StatusCodes.Status403Forbidden,
        SelfApprovalException => StatusCodes.Status403Forbidden,
        StopAuthorizationException => StatusCodes.Status403Forbidden,
        UnauthorizedAccessException => StatusCodes.Status403Forbidden,
        EngagementNotFoundException => StatusCodes.Status404NotFound,
        RoeNotFoundException => StatusCodes.Status404NotFound,
        EngagementTemplateNotFoundException => StatusCodes.Status404NotFound,
        KeyNotFoundException => StatusCodes.Status404NotFound,
        InvalidEngagementTransitionException => StatusCodes.Status409Conflict,
        InvalidRoeStateException => StatusCodes.Status409Conflict,
        InvalidApprovalStateException => StatusCodes.Status409Conflict,
        AuthorizationMissingException => StatusCodes.Status409Conflict,
        WorkBlockedException => StatusCodes.Status409Conflict,
        EngagementConcurrencyException => StatusCodes.Status409Conflict,
        RoeConcurrencyException => StatusCodes.Status409Conflict,
        ApprovalConcurrencyException => StatusCodes.Status409Conflict,
        ActionPolicyConcurrencyException => StatusCodes.Status409Conflict,
        EngagementTemplateConcurrencyException => StatusCodes.Status409Conflict,
        ArgumentException => StatusCodes.Status400BadRequest,
        _ => null
    };
}