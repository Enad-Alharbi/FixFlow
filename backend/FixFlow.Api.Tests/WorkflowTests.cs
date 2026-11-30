using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FixFlow.Api.Features.Users;

namespace FixFlow.Api.Tests;

/// <summary>The request lifecycle (Phase 9, requirements §3): who may move a request where, history, and rating.</summary>
[Collection("Api")]
public class WorkflowTests(ApiFactory factory)
{
    [Fact]
    public async Task A_request_goes_from_report_to_rating_and_every_move_is_in_the_history()
    {
        var a = await SetupAsync(await TestData.CreateTwoTenantsAsync(factory.Services));
        var request = await AssignedAsync(a);

        Assert.Equal(["start", "comment"], Actions(await OkAsync(await a.Technician.GetAsync(Url(request)))));
        await OkAsync(await MoveAsync(a.Technician, request, "start"));
        var resolved = await OkAsync(await MoveAsync(a.Technician, request, "resolve", "Replaced the washer."));
        Assert.Equal("Resolved", resolved.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, resolved.GetProperty("resolvedAt").ValueKind);

        var asOwner = await OkAsync(await a.Requester.GetAsync(Url(request)));
        Assert.Equal(["confirm", "notFixed", "comment"], Actions(asOwner));
        var closed = await OkAsync(await MoveAsync(a.Requester, request, "confirm"));
        Assert.Equal("Closed", closed.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, closed.GetProperty("closedAt").ValueKind);
        Assert.Equal(["rate"], Actions(closed));

        // Newest first: every move, who made it, and the resolution note.
        var history = closed.GetProperty("history");
        Assert.Equal(
            [("Resolved", "Closed"), ("InProgress", "Resolved"), ("Assigned", "InProgress"), ("Submitted", "Assigned")],
            history.EnumerateArray().Select(h => (h.GetProperty("fromStatus").GetString(), h.GetProperty("toStatus").GetString())));
        Assert.Equal("Replaced the washer.", history[1].GetProperty("note").GetString());
        Assert.Equal(a.TechnicianId, history[1].GetProperty("changedBy").GetProperty("id").GetGuid());

        // D11: 1–5, once, by the owner.
        var badStars = await a.Requester.PostAsJsonAsync($"{Url(request)}/rating", new { stars = 6 });
        Assert.Equal("request.rating_invalid", await FieldCodeAsync(badStars, "stars"));
        Assert.Equal("request.not_ratable", await CodeAsync(await a.Supervisor.PostAsJsonAsync($"{Url(request)}/rating", new { stars = 5 })));
        var rated = await OkAsync(await a.Requester.PostAsJsonAsync($"{Url(request)}/rating", new { stars = 4, comment = " Quick work " }));
        Assert.Equal(4, rated.GetProperty("rating").GetProperty("stars").GetInt32());
        Assert.Equal("Quick work", rated.GetProperty("rating").GetProperty("comment").GetString());
        Assert.Empty(Actions(rated));
        Assert.Equal("request.not_ratable", await CodeAsync(await a.Requester.PostAsJsonAsync($"{Url(request)}/rating", new { stars = 1 })));
        Assert.Equal("request.invalid_transition", await CodeAsync(await MoveAsync(a.Technician, request, "start")));
    }

    [Fact]
    public async Task Not_fixed_sends_it_back_to_the_same_technician_and_a_Supervisor_can_close_for_a_silent_requester()
    {
        var a = await SetupAsync(await TestData.CreateTwoTenantsAsync(factory.Services));
        var request = await AssignedAsync(a);
        await OkAsync(await MoveAsync(a.Technician, request, "start"));

        var noNote = await MoveAsync(a.Technician, request, "resolve", "  ");
        Assert.Equal("request.note_required", await FieldCodeAsync(noNote, "note"));
        await OkAsync(await MoveAsync(a.Technician, request, "resolve", "Fixed."));

        Assert.Equal("request.note_required", await FieldCodeAsync(await MoveAsync(a.Requester, request, "notFixed"), "note"));
        var reopened = await OkAsync(await MoveAsync(a.Requester, request, "notFixed", "Still dripping."));
        Assert.Equal("InProgress", reopened.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, reopened.GetProperty("resolvedAt").ValueKind);
        Assert.Equal(a.TechnicianId, reopened.GetProperty("technician").GetProperty("id").GetGuid());

        await OkAsync(await MoveAsync(a.Technician, request, "resolve", "New tap fitted."));
        Assert.Equal(["triage", "close", "comment"], Actions(await OkAsync(await a.Supervisor.GetAsync(Url(request)))));
        var closed = await OkAsync(await MoveAsync(a.Supervisor, request, "close"));
        Assert.Equal("Closed", closed.GetProperty("status").GetString());
        Assert.Equal(["rate"], Actions(await OkAsync(await a.Requester.GetAsync(Url(request))))); // the requester can still rate
    }

    [Fact]
    public async Task A_Supervisor_rejects_with_a_reason_and_a_finished_request_has_no_moves_left()
    {
        var a = await SetupAsync(await TestData.CreateTwoTenantsAsync(factory.Services));
        var request = await CreateAsync(a);

        Assert.Equal("request.invalid_transition", await CodeAsync(await MoveAsync(a.Requester, request, "reject", "No.")));
        Assert.Equal("request.note_required", await FieldCodeAsync(await MoveAsync(a.Supervisor, request, "reject"), "note"));
        var rejected = await OkAsync(await MoveAsync(a.Supervisor, request, "reject", "Not our building."));
        Assert.Equal("Rejected", rejected.GetProperty("status").GetString());
        Assert.Equal("Not our building.", rejected.GetProperty("history")[0].GetProperty("note").GetString());

        // The requester sees why, and nobody can move it any more.
        var asOwner = await OkAsync(await a.Requester.GetAsync(Url(request)));
        Assert.Equal("Not our building.", asOwner.GetProperty("history")[0].GetProperty("note").GetString());
        Assert.Empty(Actions(asOwner));
        Assert.Empty(Actions(await OkAsync(await a.Supervisor.GetAsync(Url(request)))));
        foreach (var action in new[] { "cancel", "reject", "start", "confirm", "close", "unknown" })
            Assert.Equal(HttpStatusCode.Conflict, (await MoveAsync(a.Supervisor, request, action, "x")).StatusCode);
    }

    [Fact]
    public async Task Only_the_current_technician_works_the_request_and_other_tenants_cannot_reach_it()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var a = await SetupAsync(t);
        var request = await AssignedAsync(a);
        var stranger = await TestData.ClientAsAsync(factory, await TestData.CreateUserAsync(factory.Services, t.A.Id, UserRole.Technician));
        var supervisorB = await TestData.ClientAsAsync(factory, t.UsersB[UserRole.Supervisor]);

        Assert.Equal(HttpStatusCode.NotFound, (await MoveAsync(stranger, request, "start")).StatusCode);       // never held it
        Assert.Equal(HttpStatusCode.NotFound, (await MoveAsync(supervisorB, request, "reject", "x")).StatusCode); // other tenant
        Assert.Equal("request.invalid_transition", await CodeAsync(await MoveAsync(a.Requester, request, "start")));
        Assert.Equal("request.invalid_transition", await CodeAsync(await MoveAsync(a.Supervisor, request, "start")));

        // After a reassign the previous technician can still read it (D9) but no longer move it.
        var second = await TestData.CreateUserAsync(factory.Services, t.A.Id, UserRole.Technician);
        await OkAsync(await AssignToAsync(a.Supervisor, await OkAsync(await a.Supervisor.GetAsync(Url(request))), second.Id));
        Assert.Empty(Actions(await OkAsync(await a.Technician.GetAsync(Url(request)))));
        Assert.Equal("request.invalid_transition", await CodeAsync(await MoveAsync(a.Technician, request, "start")));
    }

    [Fact]
    public async Task Confirm_and_close_at_the_same_instant_close_the_request_once()
    {
        var a = await SetupAsync(await TestData.CreateTwoTenantsAsync(factory.Services));
        var request = await AssignedAsync(a);
        await OkAsync(await MoveAsync(a.Technician, request, "start"));
        await OkAsync(await MoveAsync(a.Technician, request, "resolve", "Done."));

        var responses = await Task.WhenAll(MoveAsync(a.Requester, request, "confirm"), MoveAsync(a.Supervisor, request, "close"));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order());
        var details = await OkAsync(await a.Supervisor.GetAsync(Url(request)));
        Assert.Single(details.GetProperty("history").EnumerateArray(), h => h.GetProperty("toStatus").GetString() == "Closed");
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

    private static async Task<JsonElement> AssignedAsync(Tenant a) =>
        await OkAsync(await AssignToAsync(a.Supervisor, await CreateAsync(a), a.TechnicianId));

    private static Task<HttpResponseMessage> AssignToAsync(HttpClient client, JsonElement read, Guid technicianId) =>
        client.PostAsJsonAsync($"{Url(read)}/assign", new { technicianId, rowVersion = read.GetProperty("rowVersion").GetString() });

    private static Task<HttpResponseMessage> MoveAsync(HttpClient client, JsonElement request, string action, string? note = null) =>
        client.PostAsJsonAsync($"{Url(request)}/transitions", new { action, note });

    private static string Url(JsonElement request) => $"/api/requests/{request.GetProperty("id").GetGuid()}";
    private static string[] Actions(JsonElement details) => [.. details.GetProperty("actions").EnumerateArray().Select(e => e.GetString()!)];

    private static async Task<JsonElement> OkAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();

    private static async Task<string?> FieldCodeAsync(HttpResponseMessage response, string field) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").GetProperty(field)[0].GetString();
}
