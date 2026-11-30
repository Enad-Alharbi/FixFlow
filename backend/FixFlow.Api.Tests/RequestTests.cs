using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FixFlow.Api.Features.Users;
using FixFlow.Api.Infrastructure.Data;

namespace FixFlow.Api.Tests;

/// <summary>Maintenance requests (Phase 7): numbering, who sees and edits what, cancel, search, and tenant isolation.</summary>
[Collection("Api")]
public class RequestTests(ApiFactory factory)
{
    // ---- Isolation and visibility ----

    [Fact]
    public async Task Numbers_are_per_tenant_and_another_tenant_cannot_see_or_touch_a_request()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var a = await SetupAsync(t.UsersA);
        var b = await SetupAsync(t.UsersB);

        var first = await CreateAsync(a.Requester, a.CategoryId);
        var second = await CreateAsync(a.Requester, a.CategoryId);
        var inB = await CreateAsync(b.Requester, b.CategoryId);
        Assert.Equal(1, first.GetProperty("number").GetInt32());
        Assert.Equal(2, second.GetProperty("number").GetInt32());
        Assert.Equal(1, inB.GetProperty("number").GetInt32()); // B counts from 1 on its own

        var url = $"/api/requests/{Id(first)}";
        foreach (var other in new[] { b.Supervisor, b.Requester })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync(url, UpdateBody(first, priority: "High"))).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"{url}/cancel", null)).StatusCode);
            Assert.DoesNotContain(Id(first), Ids(await other.GetFromJsonAsync<JsonElement>("/api/requests")));
        }

        // B can't file a request under A's category either: it is "not usable", like an id that doesn't exist.
        var foreign = await b.Requester.PostAsJsonAsync("/api/requests", CreateBody(a.CategoryId));
        Assert.Equal("request.category_invalid", await FieldCodeAsync(foreign, "categoryId"));
    }

    [Fact]
    public async Task Requesters_see_their_own_Supervisors_see_all_Technicians_see_none_yet()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var a = await SetupAsync(t.UsersA);
        var otherRequester = await TestData.ClientAsAsync(factory, await TestData.CreateUserAsync(factory.Services, t.A.Id, UserRole.Requester));
        var technician = await TestData.ClientAsAsync(factory, t.UsersA[UserRole.Technician]);

        var mine = Id(await CreateAsync(a.Requester, a.CategoryId));
        var theirs = Id(await CreateAsync(otherRequester, a.CategoryId));

        Assert.Equal([mine], Ids(await a.Requester.GetFromJsonAsync<JsonElement>("/api/requests")));
        Assert.Equal(HttpStatusCode.NotFound, (await a.Requester.GetAsync($"/api/requests/{theirs}")).StatusCode);
        Assert.Equal([theirs, mine], Ids(await a.Supervisor.GetFromJsonAsync<JsonElement>("/api/requests"))); // newest first

        Assert.Empty(Ids(await technician.GetFromJsonAsync<JsonElement>("/api/requests")));
        Assert.Equal(HttpStatusCode.NotFound, (await technician.GetAsync($"/api/requests/{mine}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await technician.PostAsJsonAsync("/api/requests", CreateBody(a.CategoryId))).StatusCode);

        var admin = await TestData.ClientAsAsync(factory, await TestData.CreateUserAsync(factory.Services, null, UserRole.PlatformAdmin));
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/requests")).StatusCode);
    }

    [Fact]
    public async Task Concurrent_creates_get_distinct_numbers()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var a = await SetupAsync(t.UsersA);

        var responses = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => a.Requester.PostAsJsonAsync("/api/requests", CreateBody(a.CategoryId))));
        var numbers = new List<int>();
        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            numbers.Add((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("number").GetInt32());
        }
        Assert.Equal(Enumerable.Range(1, 8), numbers.Order());
    }

    // ---- Validation ----

    [Fact]
    public async Task Create_checks_text_priority_category_and_location()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var a = await SetupAsync(t.UsersA);

        var empty = await a.Requester.PostAsJsonAsync("/api/requests", new { title = "ab", description = " " });
        var body = await empty.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        foreach (var (field, code) in new[]
                 {
                     ("title", "request.title_invalid"), ("description", "request.description_invalid"),
                     ("suggestedPriority", "request.priority_invalid"), ("categoryId", "request.category_invalid"),
                 })
            Assert.Equal(code, body.GetProperty("errors").GetProperty(field)[0].GetString());

        // A place under an inactive building can't be chosen (D25), nor can an inactive category.
        var building = await CreatedIdAsync(await a.Supervisor.PostAsJsonAsync("/api/locations", new { name = "Old wing" }));
        var floor = await CreatedIdAsync(await a.Supervisor.PostAsJsonAsync("/api/locations", new { name = "Floor 1", parentId = building }));
        await a.Supervisor.PostAsync($"/api/locations/{building}/deactivate", null);
        Assert.Equal("request.location_invalid", await FieldCodeAsync(
            await a.Requester.PostAsJsonAsync("/api/requests", CreateBody(a.CategoryId, floor)), "locationId"));

        await a.Supervisor.PostAsync($"/api/locations/{building}/reactivate", null);
        var created = await CreateAsync(a.Requester, a.CategoryId, floor);
        Assert.Equal(["Old wing", "Floor 1"], created.GetProperty("locationPath").EnumerateArray().Select(e => e.GetString()));

        await a.Supervisor.PostAsync($"/api/categories/{a.CategoryId}/deactivate", null);
        Assert.Equal("request.category_invalid", await FieldCodeAsync(
            await a.Requester.PostAsJsonAsync("/api/requests", CreateBody(a.CategoryId)), "categoryId"));
    }

    // ---- Editing ----

    [Fact]
    public async Task The_owner_edits_details_and_the_Supervisor_sets_the_final_priority()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var a = await SetupAsync(t.UsersA);
        var request = await CreateAsync(a.Requester, a.CategoryId);
        var url = $"/api/requests/{Id(request)}";
        Assert.Equal(["edit", "cancel", "comment"], Actions(request));
        Assert.Equal(JsonValueKind.Null, request.GetProperty("priority").ValueKind); // not set until the Supervisor does

        var edited = await OkAsync(await a.Requester.PutAsJsonAsync(url, UpdateBody(request, title: "Leak under the sink")));
        Assert.Equal("Leak under the sink", edited.GetProperty("title").GetString());

        // The requester can't set the final priority; the Supervisor can't rewrite someone else's words.
        var priorityByRequester = await a.Requester.PutAsJsonAsync(url, UpdateBody(edited, priority: "Critical"));
        Assert.Equal(HttpStatusCode.Forbidden, priorityByRequester.StatusCode);
        Assert.Equal("request.field_not_editable", await CodeAsync(priorityByRequester));
        Assert.Equal(HttpStatusCode.Forbidden, (await a.Supervisor.PutAsJsonAsync(url, UpdateBody(edited, title: "Mine now"))).StatusCode);

        var asSupervisor = await OkAsync(await a.Supervisor.GetAsync(url));
        Assert.Equal(["triage", "assign", "reject", "comment"], Actions(asSupervisor));
        var triaged = await OkAsync(await a.Supervisor.PutAsJsonAsync(url, UpdateBody(asSupervisor, priority: "High")));
        Assert.Equal("High", triaged.GetProperty("priority").GetString());

        // The requester's form still holds the old version: their save is refused, not silently lost.
        var stale = await a.Requester.PutAsJsonAsync(url, UpdateBody(edited, title: "Second thoughts"));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("concurrency.conflict", await CodeAsync(stale));
    }

    [Fact]
    public async Task Only_the_owner_cancels_and_only_while_submitted()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var a = await SetupAsync(t.UsersA);
        var request = await CreateAsync(a.Requester, a.CategoryId);
        var url = $"/api/requests/{Id(request)}";

        var bySupervisor = await a.Supervisor.PostAsync($"{url}/cancel", null);
        Assert.Equal(HttpStatusCode.Conflict, bySupervisor.StatusCode);
        Assert.Equal("request.invalid_transition", await CodeAsync(bySupervisor));

        var cancelled = await OkAsync(await a.Requester.PostAsync($"{url}/cancel", null));
        Assert.Equal("Cancelled", cancelled.GetProperty("status").GetString());
        Assert.Empty(Actions(cancelled));

        Assert.Equal(HttpStatusCode.Conflict, (await a.Requester.PostAsync($"{url}/cancel", null)).StatusCode);
        var edit = await a.Requester.PutAsJsonAsync(url, UpdateBody(cancelled, title: "Too late"));
        Assert.Equal("request.not_editable", await CodeAsync(edit));
    }

    // ---- Search ----

    [Fact]
    public async Task Search_finds_the_number_and_ignores_Arabic_spelling_variants()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var a = await SetupAsync(t.UsersA);
        var arabic = Id(await CreateAsync(a.Requester, a.CategoryId, title: "تسريب مياه في الطابق الأول"));
        var english = await CreateAsync(a.Requester, a.CategoryId, title: "Broken projector");

        Assert.Equal([arabic], await SearchAsync(a.Requester, "الاول"));      // أ written as ا
        Assert.Equal([arabic], await SearchAsync(a.Requester, "مِيَاه"));     // with tashkeel
        Assert.Equal([Id(english)], await SearchAsync(a.Requester, "PROJECTOR"));
        Assert.Equal([Id(english)], await SearchAsync(a.Requester, "REQ-000002"));
        Assert.Equal([Id(english)], await SearchAsync(a.Requester, "2"));
        Assert.Empty(await SearchAsync(a.Requester, "100%"));
    }

    [Theory]
    [InlineData("مُدَرِّسَة", "مدرسه")]
    [InlineData("إلى آخر", "الي اخر")]
    [InlineData("Café ÀB", "café àb")]
    [InlineData("مـــرحبا", "مرحبا")]
    public void Search_normalization_follows_ADR_0003(string input, string expected) =>
        Assert.Equal(expected, SearchText.Normalize(input));

    // ---- Reference data in use ----

    [Fact]
    public async Task A_category_or_place_used_by_a_request_cannot_be_deleted()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var a = await SetupAsync(t.UsersA);
        var room = await CreatedIdAsync(await a.Supervisor.PostAsJsonAsync("/api/locations", new { name = "Gym" }));
        await CreateAsync(a.Requester, a.CategoryId, room);

        var category = await a.Supervisor.DeleteAsync($"/api/categories/{a.CategoryId}");
        Assert.Equal(HttpStatusCode.Conflict, category.StatusCode);
        Assert.Equal("category.in_use", await CodeAsync(category));
        var location = await a.Supervisor.DeleteAsync($"/api/locations/{room}");
        Assert.Equal("location.in_use", await CodeAsync(location));
    }

    // ---- Helpers ----

    private record Tenant(HttpClient Supervisor, HttpClient Requester, Guid CategoryId);

    private async Task<Tenant> SetupAsync(IReadOnlyDictionary<UserRole, Features.Users.ApplicationUser> users)
    {
        var supervisor = await TestData.ClientAsAsync(factory, users[UserRole.Supervisor]);
        var requester = await TestData.ClientAsAsync(factory, users[UserRole.Requester]);
        var category = await CreatedIdAsync(await supervisor.PostAsJsonAsync("/api/categories", new { name = "Plumbing" }));
        return new Tenant(supervisor, requester, category);
    }

    private static object CreateBody(Guid categoryId, Guid? locationId = null, string title = "Leaking tap") =>
        new { title, description = "Water drips all day.", categoryId, locationId, suggestedPriority = "Medium" };

    private static async Task<JsonElement> CreateAsync(HttpClient client, Guid categoryId, Guid? locationId = null, string title = "Leaking tap")
    {
        var response = await client.PostAsJsonAsync("/api/requests", CreateBody(categoryId, locationId, title));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>The details as read, with the given changes: what the edit form would send.</summary>
    private static Dictionary<string, object?> UpdateBody(JsonElement details, string? title = null, string? priority = null) => new()
    {
        ["title"] = title ?? details.GetProperty("title").GetString(),
        ["description"] = details.GetProperty("description").GetString(),
        ["categoryId"] = details.GetProperty("categoryId").GetGuid(),
        ["locationId"] = details.GetProperty("locationId").ValueKind == JsonValueKind.Null ? null : details.GetProperty("locationId").GetGuid(),
        ["suggestedPriority"] = details.GetProperty("suggestedPriority").GetString(),
        ["priority"] = priority ?? (details.GetProperty("priority").ValueKind == JsonValueKind.Null ? null : details.GetProperty("priority").GetString()),
        ["rowVersion"] = details.GetProperty("rowVersion").GetString(),
    };

    private static async Task<List<Guid>> SearchAsync(HttpClient client, string term) =>
        Ids(await client.GetFromJsonAsync<JsonElement>($"/api/requests?search={Uri.EscapeDataString(term)}"));

    private static List<Guid> Ids(JsonElement page) => [.. page.GetProperty("items").EnumerateArray().Select(Id)];
    private static Guid Id(JsonElement item) => item.GetProperty("id").GetGuid();
    private static string[] Actions(JsonElement details) => [.. details.GetProperty("actions").EnumerateArray().Select(e => e.GetString()!)];

    private static async Task<JsonElement> OkAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<Guid> CreatedIdAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();

    private static async Task<string?> FieldCodeAsync(HttpResponseMessage response, string field) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").GetProperty(field)[0].GetString();
}
