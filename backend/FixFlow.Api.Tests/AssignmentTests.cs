using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FixFlow.Api.Features.Users;

namespace FixFlow.Api.Tests;

/// <summary>Technicians and assignment (Phase 8): who can be assigned, who sees what, history, and races.</summary>
[Collection("Api")]
public class AssignmentTests(ApiFactory factory)
{
    [Fact]
    public async Task Assigning_moves_the_request_to_Assigned_and_shows_the_technician_to_everyone_involved()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var a = await SetupAsync(t);
        var request = await CreateAsync(a);

        var assigned = await OkAsync(await AssignAsync(a.Supervisor, request, a.TechnicianId));
        Assert.Equal("Assigned", assigned.GetProperty("status").GetString());
        Assert.Equal(a.TechnicianId, assigned.GetProperty("technician").GetProperty("id").GetGuid());
        var history = assigned.GetProperty("assignments");
        Assert.Equal(1, history.GetArrayLength());
        Assert.Equal(JsonValueKind.Null, history[0].GetProperty("endedAt").ValueKind);
        Assert.Contains("assign", Actions(assigned)); // reassign stays possible

        // The requester sees who has it, and can no longer edit or cancel (both are for Submitted only).
        var asRequester = await OkAsync(await a.Requester.GetAsync(Url(request)));
        Assert.Equal(a.TechnicianId, asRequester.GetProperty("technician").GetProperty("id").GetGuid());
        Assert.Equal(["comment"], Actions(asRequester));

        // The technician sees it in their queue; the list carries the technician too.
        var queue = await a.Technician.GetFromJsonAsync<JsonElement>($"/api/requests?technicianId={a.TechnicianId}");
        Assert.Equal([Id(request)], Ids(queue));
        Assert.Equal(a.TechnicianId, queue.GetProperty("items")[0].GetProperty("technician").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task After_a_reassign_the_previous_technician_keeps_read_access_but_it_leaves_their_queue()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var a = await SetupAsync(t);
        var second = await TestData.CreateUserAsync(factory.Services, t.A.Id, UserRole.Technician);
        var secondClient = await TestData.ClientAsAsync(factory, second);
        var request = await CreateAsync(a);

        var first = await OkAsync(await AssignAsync(a.Supervisor, request, a.TechnicianId));
        Assert.Empty(Ids(await secondClient.GetFromJsonAsync<JsonElement>("/api/requests"))); // not theirs yet
        var reassigned = await OkAsync(await AssignAsync(a.Supervisor, first, second.Id));

        var history = reassigned.GetProperty("assignments");
        Assert.Equal(2, history.GetArrayLength());
        Assert.Equal(second.Id, history[0].GetProperty("technician").GetProperty("id").GetGuid()); // newest first
        Assert.NotEqual(JsonValueKind.Null, history[1].GetProperty("endedAt").ValueKind);

        // D9: the first technician can still open it (read-only), but it is no longer in their queue.
        Assert.Equal(HttpStatusCode.OK, (await a.Technician.GetAsync(Url(request))).StatusCode);
        Assert.Empty(Ids(await a.Technician.GetFromJsonAsync<JsonElement>($"/api/requests?technicianId={a.TechnicianId}")));
        Assert.Equal([Id(request)], Ids(await secondClient.GetFromJsonAsync<JsonElement>($"/api/requests?technicianId={second.Id}")));
    }

    [Fact]
    public async Task Only_an_active_Technician_of_the_same_tenant_can_be_assigned()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var a = await SetupAsync(t);
        var request = await CreateAsync(a);
        var inactive = await TestData.CreateUserAsync(factory.Services, t.A.Id, UserRole.Technician);
        await TestData.UpdateUserAsync(factory.Services, inactive.Id, u => u.IsActive = false);

        foreach (var notEligible in new[]
                 {
                     t.UsersB[UserRole.Technician].Id, // another tenant
                     t.UsersA[UserRole.Requester].Id,  // wrong role
                     inactive.Id,                       // deactivated
                     Guid.NewGuid(),                    // doesn't exist
                 })
        {
            var response = await AssignAsync(a.Supervisor, request, notEligible);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("request.technician_invalid", await FieldCodeAsync(response, "technicianId"));
        }

        var assigned = await OkAsync(await AssignAsync(a.Supervisor, request, a.TechnicianId));
        var again = await AssignAsync(a.Supervisor, assigned, a.TechnicianId);
        Assert.Equal("request.already_assigned", await CodeAsync(again));

        // A page opened before the assignment can't assign over it.
        var stale = await AssignAsync(a.Supervisor, request, t.UsersA[UserRole.Technician].Id);
        Assert.Equal("concurrency.conflict", await CodeAsync(stale));
    }

    [Fact]
    public async Task Only_the_tenants_Supervisor_assigns_and_never_a_finished_request()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var a = await SetupAsync(t);
        var request = await CreateAsync(a);
        var supervisorB = await TestData.ClientAsAsync(factory, t.UsersB[UserRole.Supervisor]);

        Assert.Equal(HttpStatusCode.Forbidden, (await AssignAsync(a.Requester, request, a.TechnicianId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await AssignAsync(a.Technician, request, a.TechnicianId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AssignAsync(supervisorB, request, a.TechnicianId)).StatusCode);

        var cancelled = await OkAsync(await a.Requester.PostAsync($"{Url(request)}/cancel", null));
        var late = await AssignAsync(a.Supervisor, cancelled, a.TechnicianId);
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Equal("request.invalid_transition", await CodeAsync(late));
    }

    [Fact]
    public async Task The_technician_list_shows_this_tenants_eligible_technicians_with_their_open_work()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var a = await SetupAsync(t);
        var idle = await TestData.CreateUserAsync(factory.Services, t.A.Id, UserRole.Technician);
        var gone = await TestData.CreateUserAsync(factory.Services, t.A.Id, UserRole.Technician);
        await TestData.UpdateUserAsync(factory.Services, gone.Id, u => u.IsDeleted = true);
        await AssignAsync(a.Supervisor, await CreateAsync(a), a.TechnicianId);
        await AssignAsync(a.Supervisor, await CreateAsync(a), a.TechnicianId);

        var list = await a.Supervisor.GetFromJsonAsync<JsonElement>("/api/technicians");
        var counts = list.EnumerateArray().ToDictionary(e => e.GetProperty("id").GetGuid(), e => e.GetProperty("openCount").GetInt32());
        Assert.Equal(new Dictionary<Guid, int> { [a.TechnicianId] = 2, [idle.Id] = 0 }, counts); // not B's, not the deleted one

        Assert.Equal(HttpStatusCode.Forbidden, (await a.Requester.GetAsync("/api/technicians")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await a.Technician.GetAsync("/api/technicians")).StatusCode);
    }

    [Fact]
    public async Task Two_Supervisors_assigning_at_once_leave_exactly_one_assignment()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var a = await SetupAsync(t);
        var otherSupervisor = await TestData.ClientAsAsync(factory,
            await TestData.CreateUserAsync(factory.Services, t.A.Id, UserRole.Supervisor));
        var second = await TestData.CreateUserAsync(factory.Services, t.A.Id, UserRole.Technician);
        var request = await CreateAsync(a);

        var responses = await Task.WhenAll(
            AssignAsync(a.Supervisor, request, a.TechnicianId),
            AssignAsync(otherSupervisor, request, second.Id));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order());
        var details = await OkAsync(await a.Supervisor.GetAsync(Url(request)));
        Assert.Equal(1, details.GetProperty("assignments").GetArrayLength());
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

    /// <summary>Assigns with the version the caller last read (from <paramref name="read"/>).</summary>
    private static Task<HttpResponseMessage> AssignAsync(HttpClient client, JsonElement read, Guid technicianId) =>
        client.PostAsJsonAsync($"{Url(read)}/assign", new { technicianId, rowVersion = read.GetProperty("rowVersion").GetString() });

    private static string Url(JsonElement request) => $"/api/requests/{Id(request)}";
    private static Guid Id(JsonElement item) => item.GetProperty("id").GetGuid();
    private static List<Guid> Ids(JsonElement page) => [.. page.GetProperty("items").EnumerateArray().Select(Id)];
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
