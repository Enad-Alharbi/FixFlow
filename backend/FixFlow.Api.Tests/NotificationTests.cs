using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FixFlow.Api.Features.Users;
using FixFlow.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FixFlow.Api.Tests;

/// <summary>Notifications (D33): who hears about what, never the actor, internal messages, reading, isolation.</summary>
[Collection("Api")]
public class NotificationTests(ApiFactory factory)
{
    [Fact]
    public async Task Each_event_reaches_the_right_people_and_never_the_one_who_did_it()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var a = await SetupAsync(t);
        // An inactive Supervisor hears nothing.
        var inactive = await TestData.CreateUserAsync(factory.Services, t.A.Id, UserRole.Supervisor);
        await TestData.UpdateUserAsync(factory.Services, inactive.Id, u => u.IsActive = false);

        var request = await CreateAsync(a);
        Assert.Equal(["RequestCreated"], await TypesAsync(a.Supervisor));
        Assert.Empty(await TypesAsync(a.Requester));

        var item = (await ListAsync(a.Supervisor)).GetProperty("items")[0];
        Assert.Equal(request.GetProperty("number").GetInt32(), item.GetProperty("request").GetProperty("number").GetInt32());
        Assert.Equal("Leaking tap", item.GetProperty("request").GetProperty("title").GetString());
        Assert.Equal(t.UsersA[UserRole.Requester].Id, item.GetProperty("actor").GetProperty("id").GetGuid());
        Assert.False(item.GetProperty("read").GetBoolean());

        await AssignAsync(a, request);
        Assert.Equal(["AssignedToYou"], await TypesAsync(a.Technician));
        Assert.Equal(["TechnicianAssigned"], await TypesAsync(a.Requester));
        Assert.Equal(["RequestCreated"], await TypesAsync(a.Supervisor));

        await MoveAsync(a.Technician, request, "start");
        await MoveAsync(a.Technician, request, "resolve", "New washer.");
        Assert.Equal(["StatusChanged:resolve", "StatusChanged:start", "TechnicianAssigned"], await TypesAsync(a.Requester));
        Assert.Equal(["AssignedToYou"], await TypesAsync(a.Technician));

        // Not fixed also goes to Supervisors.
        await MoveAsync(a.Requester, request, "notFixed", "Still drips.");
        Assert.Equal(["StatusChanged:notFixed", "AssignedToYou"], await TypesAsync(a.Technician));
        Assert.Equal(["StatusChanged:notFixed", "RequestCreated"], await TypesAsync(a.Supervisor));
        Assert.Equal(0, await UnreadAsync(await TestData.ClientAsAsync(factory, t.UsersB[UserRole.Supervisor])));

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FixFlowDbContext>();
        Assert.False(await db.Notifications.IgnoreQueryFilters().AnyAsync(n => n.RecipientId == inactive.Id));
    }

    [Fact]
    public async Task Messages_notify_the_other_side_and_internal_ones_never_reach_the_requester()
    {
        var a = await SetupAsync(await TestData.CreateTwoTenantsAsync(factory.Services));
        var request = await CreateAsync(a);
        await AssignAsync(a, request);
        await a.Requester.PostAsync("/api/notifications/read-all", null);
        await a.Technician.PostAsync("/api/notifications/read-all", null);

        await CommentAsync(a.Requester, request, "When will you come?");
        Assert.Equal(1, await UnreadAsync(a.Technician));

        await CommentAsync(a.Supervisor, request, "Check the valve too.", @internal: true);
        Assert.Equal(2, await UnreadAsync(a.Technician));
        Assert.Equal(0, await UnreadAsync(a.Requester));

        await CommentAsync(a.Technician, request, "Tomorrow morning.");
        Assert.Equal(1, await UnreadAsync(a.Requester));
        Assert.Equal(2, await UnreadAsync(a.Technician)); // not told about their own message
    }

    [Fact]
    public async Task People_read_and_mark_only_their_own_notifications()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var a = await SetupAsync(t);
        var first = await CreateAsync(a);
        await CreateAsync(a);
        Assert.Equal(2, await UnreadAsync(a.Supervisor));
        var id = (await ListAsync(a.Supervisor)).GetProperty("items")[1].GetProperty("id").GetGuid();

        // Someone else in the same tenant, or anyone in another tenant: not found, and nothing changes.
        var supervisorB = await TestData.ClientAsAsync(factory, t.UsersB[UserRole.Supervisor]);
        foreach (var outsider in new[] { a.Requester, supervisorB })
            Assert.Equal(HttpStatusCode.NotFound, (await outsider.PostAsync($"/api/notifications/{id}/read", null)).StatusCode);
        Assert.Equal(0, (await ListAsync(supervisorB)).GetProperty("totalCount").GetInt32());
        Assert.Equal(2, await UnreadAsync(a.Supervisor));

        Assert.Equal(HttpStatusCode.NoContent, (await a.Supervisor.PostAsync($"/api/notifications/{id}/read", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Supervisor.PostAsync($"/api/notifications/{id}/read", null)).StatusCode);
        Assert.Equal(1, await UnreadAsync(a.Supervisor));
        var unread = await ListAsync(a.Supervisor, "?unreadOnly=true");
        Assert.Equal(1, unread.GetProperty("totalCount").GetInt32());
        Assert.NotEqual(first.GetProperty("id").GetGuid(), unread.GetProperty("items")[0].GetProperty("request").GetProperty("id").GetGuid());

        Assert.Equal(HttpStatusCode.NoContent, (await a.Supervisor.PostAsync("/api/notifications/read-all", null)).StatusCode);
        Assert.Equal(0, await UnreadAsync(a.Supervisor));
        Assert.Equal(2, (await ListAsync(a.Supervisor)).GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task The_platform_admin_and_anonymous_callers_have_no_notifications()
    {
        var admin = await TestData.ClientAsAsync(factory, await TestData.CreateUserAsync(factory.Services, null, UserRole.PlatformAdmin));
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/notifications/unread-count")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await TestData.Client(factory).GetAsync("/api/notifications")).StatusCode);
    }

    // ---- Helpers ----

    private record Tenant(HttpClient Supervisor, HttpClient Requester, HttpClient Technician, Guid TechnicianId, Guid CategoryId);

    private async Task<Tenant> SetupAsync(TwoTenants t)
    {
        var supervisor = await TestData.ClientAsAsync(factory, t.UsersA[UserRole.Supervisor]);
        var category = await supervisor.PostAsJsonAsync("/api/categories", new { name = "Plumbing" });
        Assert.Equal(HttpStatusCode.Created, category.StatusCode);
        return new Tenant(supervisor,
            await TestData.ClientAsAsync(factory, t.UsersA[UserRole.Requester]),
            await TestData.ClientAsAsync(factory, t.UsersA[UserRole.Technician]),
            t.UsersA[UserRole.Technician].Id,
            (await category.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());
    }

    private static async Task<JsonElement> CreateAsync(Tenant a)
    {
        var response = await a.Requester.PostAsJsonAsync("/api/requests", new
        {
            title = "Leaking tap", description = "Drips all day.", categoryId = a.CategoryId, suggestedPriority = "Medium",
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task AssignAsync(Tenant a, JsonElement request)
    {
        var response = await a.Supervisor.PostAsJsonAsync($"{Url(request)}/assign",
            new { technicianId = a.TechnicianId, rowVersion = request.GetProperty("rowVersion").GetString() });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task MoveAsync(HttpClient client, JsonElement request, string action, string? note = null) =>
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"{Url(request)}/transitions", new { action, note })).StatusCode);

    private static async Task CommentAsync(HttpClient client, JsonElement request, string body, bool @internal = false)
    {
        var response = await client.PostAsync($"{Url(request)}/comments", new MultipartFormDataContent
        {
            { new StringContent(body), "body" }, { new StringContent(@internal ? "true" : "false"), "internal" },
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static async Task<JsonElement> ListAsync(HttpClient client, string query = "")
    {
        var response = await client.GetAsync($"/api/notifications{query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>Newest first, as "Type" or "Type:action".</summary>
    private static async Task<string[]> TypesAsync(HttpClient client) =>
        [.. (await ListAsync(client)).GetProperty("items").EnumerateArray().Select(n =>
            n.GetProperty("action").GetString() is { } action
                ? $"{n.GetProperty("type").GetString()}:{action}"
                : n.GetProperty("type").GetString()!)];

    private static async Task<int> UnreadAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/notifications/unread-count")).GetProperty("count").GetInt32();

    private static string Url(JsonElement request) => $"/api/requests/{request.GetProperty("id").GetGuid()}";
}
