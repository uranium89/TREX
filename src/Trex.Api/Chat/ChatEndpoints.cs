using Trex.Api.Governance;
using Trex.Application.Chat;

namespace Trex.Api.Chat;

public static class ChatEndpoints
{
    public static void MapChatEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var group = app.MapGroup("/api/chat").AddEndpointFilter<ActorEndpointFilter>();

        group.MapGet("/conversations", ListAsync);
        group.MapPost("/conversations", CreateAsync);
        group.MapGet("/conversations/{id:guid}", GetAsync);
        group.MapPost("/conversations/{id:guid}/messages", SendAsync);
        group.MapGet("/references", SearchReferencesAsync);
    }

    private static async Task<IResult> ListAsync(
        string? agentId,
        HttpContext http,
        ChatService chat,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        return Results.Ok(await chat.ListAsync(caller.TenantId, agentId, cancellationToken));
    }

    private static async Task<IResult> CreateAsync(
        CreateChatConversationRequest request,
        HttpContext http,
        ChatService chat,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var conversation = await chat.CreateAsync(
            caller.TenantId, caller.Actor.Id, request, cancellationToken);
        return Results.Created($"/api/chat/conversations/{conversation.Id}", conversation);
    }

    private static async Task<IResult> GetAsync(
        Guid id,
        HttpContext http,
        ChatService chat,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        var conversation = await chat.GetAsync(caller.TenantId, id, cancellationToken);
        return conversation is null ? Results.NotFound() : Results.Ok(conversation);
    }

    private static async Task<IResult> SendAsync(
        Guid id,
        SendChatMessageRequest request,
        HttpContext http,
        ChatService chat,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        try
        {
            return Results.Ok(await chat.SendAsync(
                caller.TenantId, caller.Actor.Id, id, request, cancellationToken));
        }
        catch (ChatHintDeniedException exception)
        {
            return Results.Problem(
                title: "The advisory hint was rejected.",
                detail: exception.Message,
                statusCode: StatusCodes.Status403Forbidden);
        }
    }

    private static async Task<IResult> SearchReferencesAsync(
        Guid? engagementId,
        string? q,
        HttpContext http,
        ChatService chat,
        CancellationToken cancellationToken)
    {
        var caller = ApiCaller.From(http);
        return Results.Ok(await chat.SearchReferencesAsync(
            caller.TenantId, engagementId, q, cancellationToken));
    }
}