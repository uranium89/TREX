using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Trex.Application.Governance.Contracts;
using Trex.Domain.Engagements;
using Trex.Domain.Governance;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class UrlEngagementSetupApiTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task From_url_stages_draft_engagement_scoped_roe_and_safe_policy()
    {
        var tenant = NewTenant();
        var creator = Client("operator-1", tenant);

        var response = await creator.PostAsJsonAsync(
            "/api/governance/engagements/from-url",
            ValidRequest(),
            JsonOptions);

        await EnsureSuccessAsync(response);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var setup = (await response.Content.ReadFromJsonAsync<UrlEngagementSetupResponse>(JsonOptions))!;

        Assert.Equal(EngagementState.Draft, setup.Engagement.State);
        Assert.Equal(RoeStatus.Draft, setup.DraftRoe.Status);
        Assert.Null(setup.DraftRoe.ApprovedBy);
        Assert.Contains(
            setup.DraftRoe.AllowRules,
            rule => rule.StartsWith("thaotinvu.com:80", StringComparison.Ordinal));
        Assert.DoesNotContain(ActionClass.Destructive, setup.DraftRoe.PermittedActionClasses);
        Assert.DoesNotContain(ActionClass.ActiveIntrusive, setup.DraftRoe.PermittedActionClasses);
        Assert.Equal(ApprovalMode.AutoAllow, setup.ActionPolicy.Modes[ActionClass.Passive]);
        Assert.Equal(ApprovalMode.AutoAllow, setup.ActionPolicy.Modes[ActionClass.ActiveRead]);
        Assert.Equal(ApprovalMode.RequireApproval, setup.ActionPolicy.Modes[ActionClass.ActiveIntrusive]);
        Assert.Equal(ApprovalMode.Forbid, setup.ActionPolicy.Modes[ActionClass.Destructive]);
        Assert.Equal("http://thaotinvu.com/", setup.NormalizedTargetUrl);
        Assert.Equal("thaotinvu.com", setup.TargetHost);
        Assert.Equal(80, setup.TargetPort);

        var detail = await GetAsync<EngagementDetailView>(
            creator, $"/api/governance/engagements/{setup.Engagement.Id}");
        Assert.Equal(EngagementState.Draft, detail.State);
        Assert.Null(detail.ApprovedRoe);
        Assert.Equal("http://thaotinvu.com/", detail.TargetUrl);
    }

    [Fact]
    public async Task Creator_cannot_approve_the_staged_roe()
    {
        var tenant = NewTenant();
        var creator = Client("operator-1", tenant);
        var setup = await CreateFromUrlAsync(creator);

        var selfApproval = await creator.PostAsync(
            $"/api/governance/engagements/{setup.Engagement.Id}/roe/{setup.DraftRoe.Version}/approve",
            null);

        Assert.Equal(HttpStatusCode.Forbidden, selfApproval.StatusCode);
    }

    [Fact]
    public async Task Staged_engagement_is_tenant_isolated()
    {
        var tenant = NewTenant();
        var creator = Client("operator-1", tenant);
        var setup = await CreateFromUrlAsync(creator);

        var otherTenant = Client("operator-2", NewTenant());
        var response = await otherTenant.GetAsync(
            $"/api/governance/engagements/{setup.Engagement.Id}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Invalid_target_url_returns_problem_details()
    {
        var tenant = NewTenant();
        var creator = Client("operator-1", tenant);

        var response = await creator.PostAsJsonAsync(
            "/api/governance/engagements/from-url",
            ValidRequest() with { TargetUrl = "ftp://example.com/" },
            JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(400, problem.GetProperty("status").GetInt32());
    }

    private static CreateUrlEngagementRequest ValidRequest()
    {
        var now = DateTimeOffset.UtcNow;
        return new CreateUrlEngagementRequest(
            "http://thaotinvu.com/",
            null,
            "Example Customer Security",
            new string('a', 64),
            "signature-id=test",
            now.AddHours(-1),
            now.AddHours(2),
            "UTC");
    }

    private static async Task<UrlEngagementSetupResponse> CreateFromUrlAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync(
            "/api/governance/engagements/from-url",
            ValidRequest(),
            JsonOptions);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<UrlEngagementSetupResponse>(JsonOptions))!;
    }

    private HttpClient Client(string actorId, string tenantId)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Actor-Id", actorId);
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Tenant-Id", tenantId);
        return client;
    }

    private static string NewTenant() => $"tenant-{Guid.NewGuid():N}";

    private static async Task<T> GetAsync<T>(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions))!;
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync();
            throw new Xunit.Sdk.XunitException(
                $"Expected success but got {(int)response.StatusCode}: {body}");
        }
    }
}