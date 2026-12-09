using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FixFlow.Api.Features.Users;

namespace FixFlow.Api.Tests;

/// <summary>A request's conversation (Phase 10): who reads and writes, internal comments (D12), deleting, isolation.</summary>
[Collection("Api")]
public class CommentTests(ApiFactory factory)
{
    [Fact]
    public async Task Everyone_involved_talks_on_the_request_and_internal_comments_never_reach_the_requester()
    {
        var a = await SetupAsync(await TestData.CreateTwoTenantsAsync(factory.Services));
        var request = await AssignedAsync(a);

        Assert.Equal(HttpStatusCode.Created, (await PostAsync(a.Requester, request, "When will you come?")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(a.Technician, request, "  Tomorrow morning.  ")).StatusCode);
        var internalNote = await PostAsync(a.Technician, request, "Needs a new valve, ordering it.", @internal: true);
        Assert.Equal(HttpStatusCode.Created, internalNote.StatusCode);
        Assert.True((await internalNote.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("isInternal").GetBoolean());

        // Oldest first; the Supervisor and the technician see all three, the requester only the two public ones.
        Assert.Equal(["When will you come?", "Tomorrow morning.", "Needs a new valve, ordering it."], Bodies(await ListAsync(a.Supervisor, request)));
        Assert.Equal(["When will you come?", "Tomorrow morning."], Bodies(await ListAsync(a.Requester, request)));

        // A requester can't write an internal one, and a comment needs text (or a file: AttachmentTests).
        Assert.Equal("comment.not_allowed", await CodeAsync(await PostAsync(a.Requester, request, "Secret?", @internal: true)));
        var empty = await PostAsync(a.Requester, request, "   ");
        Assert.Equal("comment.body_invalid", await FieldCodeAsync(empty, "body"));
        var tooLong = await PostAsync(a.Requester, request, new string('x', 2001));
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
    }

    [Fact]
    public async Task Only_the_author_deletes_and_the_conversation_keeps_a_placeholder()
    {
        var a = await SetupAsync(await TestData.CreateTwoTenantsAsync(factory.Services));
        var request = await AssignedAsync(a);
        var mine = await (await PostAsync(a.Requester, request, "Wrong room, sorry.")).Content.ReadFromJsonAsync<JsonElement>();
        var internalNote = await (await PostAsync(a.Technician, request, "Internal.", @internal: true)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(mine.GetProperty("canDelete").GetBoolean());

        Assert.Equal(HttpStatusCode.Forbidden, (await DeleteAsync(a.Supervisor, request, mine)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await DeleteAsync(a.Requester, request, internalNote)).StatusCode); // invisible to them
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(a.Requester, request, mine)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await DeleteAsync(a.Requester, request, mine)).StatusCode);

        var shown = (await ListAsync(a.Supervisor, request)).EnumerateArray().First();
        Assert.True(shown.GetProperty("deleted").GetBoolean());
        Assert.Equal(JsonValueKind.Null, shown.GetProperty("body").ValueKind);
        Assert.False(shown.GetProperty("canDelete").GetBoolean());
    }

    [Fact]
    public async Task A_former_technician_reads_but_cannot_write_and_a_finished_request_is_closed_for_comments()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var a = await SetupAsync(t);
        var request = await AssignedAsync(a);
        await PostAsync(a.Technician, request, "On my way.");

        var second = await TestData.CreateUserAsync(factory.Services, t.A.Id, UserRole.Technician);
        await a.Supervisor.PostAsJsonAsync($"{Url(request)}/assign", new
        {
            technicianId = second.Id,
            rowVersion = (await a.Supervisor.GetFromJsonAsync<JsonElement>(Url(request))).GetProperty("rowVersion").GetString(),
        });
        Assert.Equal(["On my way."], Bodies(await ListAsync(a.Technician, request)));
        Assert.Equal("comment.not_allowed", await CodeAsync(await PostAsync(a.Technician, request, "Still me?")));

        var submitted = await CreateAsync(a);
        await a.Requester.PostAsync($"{Url(submitted)}/cancel", null);
        Assert.Equal("comment.not_allowed", await CodeAsync(await PostAsync(a.Requester, submitted, "Too late.")));
    }

    [Fact]
    public async Task Another_tenant_and_other_requesters_cannot_reach_the_conversation()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var a = await SetupAsync(t);
        var request = await CreateAsync(a);
        await PostAsync(a.Requester, request, "Hello.");
        var supervisorB = await TestData.ClientAsAsync(factory, t.UsersB[UserRole.Supervisor]);
        var otherRequester = await TestData.ClientAsAsync(factory,
            await TestData.CreateUserAsync(factory.Services, t.A.Id, UserRole.Requester));
        var unassignedTech = await TestData.ClientAsAsync(factory, t.UsersA[UserRole.Technician]);

        foreach (var outsider in new[] { supervisorB, otherRequester, unassignedTech })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"{Url(request)}/comments")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(outsider, request, "Hi")).StatusCode);
        }
    }

    // ---- Helpers ----

    private record Tenant(HttpClient Supervisor, HttpClient Requester, HttpClient Technician, Guid TechnicianId, Guid CategoryId);

    private async Task<Tenant> SetupAsync(TwoTenants t)
    {
        var supervisor = await TestData.ClientAsAsync(factory, t.UsersA[UserRole.Supervisor]);
        var requester = await TestData.ClientAsAsync(factory, t.UsersA[UserRole.Requester]);
        var technician = await TestData.ClientAsAsync(factory, t.UsersA[UserRole.Technician]);
        var category = await supervisor.PostAsJsonAsync("/api/categories", new { name = "Plumbing" });
        Assert.Equal(HttpStatusCode.Created, category.StatusCode);
        return new Tenant(supervisor, requester, technician, t.UsersA[UserRole.Technician].Id,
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

    private static async Task<JsonElement> AssignedAsync(Tenant a)
    {
        var request = await CreateAsync(a);
        var response = await a.Supervisor.PostAsJsonAsync($"{Url(request)}/assign",
            new { technicianId = a.TechnicianId, rowVersion = request.GetProperty("rowVersion").GetString() });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, JsonElement request, string body, bool @internal = false) =>
        client.PostAsync($"{Url(request)}/comments", new MultipartFormDataContent
        {
            { new StringContent(body), "body" }, { new StringContent(@internal ? "true" : "false"), "internal" },
        });

    private static Task<HttpResponseMessage> DeleteAsync(HttpClient client, JsonElement request, JsonElement comment) =>
        client.DeleteAsync($"{Url(request)}/comments/{comment.GetProperty("id").GetGuid()}");

    private static async Task<JsonElement> ListAsync(HttpClient client, JsonElement request)
    {
        var response = await client.GetAsync($"{Url(request)}/comments");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string[] Bodies(JsonElement list) => [.. list.EnumerateArray().Select(c => c.GetProperty("body").GetString() ?? "")];
    private static string Url(JsonElement request) => $"/api/requests/{request.GetProperty("id").GetGuid()}";

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();

    private static async Task<string?> FieldCodeAsync(HttpResponseMessage response, string field) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").GetProperty(field)[0].GetString();
}
