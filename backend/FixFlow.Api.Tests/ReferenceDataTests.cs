using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FixFlow.Api.Features.Categories;
using FixFlow.Api.Features.Users;
using FixFlow.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FixFlow.Api.Tests;

/// <summary>Categories and locations (Phase 6): tenant-owned reference data, Supervisor-managed, isolated per tenant.</summary>
[Collection("Api")]
public class ReferenceDataTests(ApiFactory factory)
{
    // ---- Access ----

    [Fact]
    public async Task Members_read_Supervisors_write_others_are_kept_out()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var requester = await TestData.ClientAsAsync(factory, t.UsersA[UserRole.Requester]);
        var admin = await TestData.ClientAsAsync(factory, await TestData.CreateUserAsync(factory.Services, null, UserRole.PlatformAdmin));

        foreach (var url in new[] { "/api/categories", "/api/locations" })
        {
            Assert.Equal(HttpStatusCode.OK, (await requester.GetAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await requester.PostAsJsonAsync(url, new { name = "Nope" })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(url)).StatusCode); // no tenant: not a member
            Assert.Equal(HttpStatusCode.Unauthorized, (await TestData.Client(factory).GetAsync(url)).StatusCode);
        }
    }

    // ---- Categories ----

    [Fact]
    public async Task Categories_are_per_tenant_and_another_tenants_id_is_404()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var a = await TestData.ClientAsAsync(factory, t.UsersA[UserRole.Supervisor]);
        var b = await TestData.ClientAsAsync(factory, t.UsersB[UserRole.Supervisor]);

        var mine = await CreatedAsync(await a.PostAsJsonAsync("/api/categories", new { name = "Plumbing" }));
        // The same name is fine in another tenant: uniqueness is per tenant.
        Assert.Equal(HttpStatusCode.Created, (await b.PostAsJsonAsync("/api/categories", new { name = "Plumbing" })).StatusCode);

        var url = $"/api/categories/{mine}";
        Assert.Equal(HttpStatusCode.NotFound, (await b.PutAsJsonAsync(url, new { name = "Hijacked" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.PostAsync($"{url}/deactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.DeleteAsync(url)).StatusCode);

        var listA = await a.GetFromJsonAsync<JsonElement>("/api/categories");
        Assert.Equal(["Plumbing"], Names(listA));
        Assert.Equal(mine, listA[0].GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Category_names_are_required_and_unique_ignoring_case()
    {
        var supervisor = await SupervisorOfNewTenantAsync();

        await supervisor.PostAsJsonAsync("/api/categories", new { name = "Electrical" });
        Assert.Equal("category.name_taken", await FieldCodeAsync(await supervisor.PostAsJsonAsync("/api/categories", new { name = " ELECTRICAL " }), "name"));
        Assert.Equal("category.name_invalid", await FieldCodeAsync(await supervisor.PostAsJsonAsync("/api/categories", new { name = "  " }), "name"));
        Assert.Equal("category.name_invalid", await FieldCodeAsync(
            await supervisor.PostAsJsonAsync("/api/categories", new { name = new string('x', Category.NameMaxLength + 1) }), "name"));
    }

    [Fact]
    public async Task Inactive_categories_are_hidden_from_members_but_not_from_the_Supervisor()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var supervisor = await TestData.ClientAsAsync(factory, t.UsersA[UserRole.Supervisor]);
        var requester = await TestData.ClientAsAsync(factory, t.UsersA[UserRole.Requester]);
        var id = await CreatedAsync(await supervisor.PostAsJsonAsync("/api/categories", new { name = "Furniture" }));

        Assert.Equal(HttpStatusCode.OK, (await supervisor.PostAsync($"/api/categories/{id}/deactivate", null)).StatusCode);

        Assert.Empty(Names(await requester.GetFromJsonAsync<JsonElement>("/api/categories?includeInactive=true")));
        Assert.Equal(["Furniture"], Names(await supervisor.GetFromJsonAsync<JsonElement>("/api/categories?includeInactive=true")));
        Assert.Empty(Names(await supervisor.GetFromJsonAsync<JsonElement>("/api/categories")));

        Assert.Equal(HttpStatusCode.OK, (await supervisor.PostAsync($"/api/categories/{id}/reactivate", null)).StatusCode);
        Assert.Equal(["Furniture"], Names(await requester.GetFromJsonAsync<JsonElement>("/api/categories")));
        Assert.Equal(HttpStatusCode.NoContent, (await supervisor.DeleteAsync($"/api/categories/{id}")).StatusCode);
        Assert.Empty(Names(await supervisor.GetFromJsonAsync<JsonElement>("/api/categories?includeInactive=true")));
    }

    [Fact]
    public async Task A_new_tenant_gets_the_default_categories_in_its_language_unless_unticked()
    {
        var admin = await TestData.ClientAsAsync(factory, await TestData.CreateUserAsync(factory.Services, null, UserRole.PlatformAdmin));

        var withDefaults = await CreateTenantAsync(admin, addDefaults: null); // omitted = on
        var without = await CreateTenantAsync(admin, addDefaults: false);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FixFlowDbContext>();
        var names = await db.Categories.IgnoreQueryFilters([FixFlowDbContext.TenantFilter])
            .Where(c => c.TenantId == withDefaults).Select(c => c.Name).ToListAsync();
        Assert.Equal(DefaultCategories.For("ar").Order(), names.Order());
        Assert.False(await db.Categories.IgnoreQueryFilters([FixFlowDbContext.TenantFilter]).AnyAsync(c => c.TenantId == without));
    }

    // ---- Locations ----

    [Fact]
    public async Task Locations_form_a_tree_of_at_most_three_levels()
    {
        var supervisor = await SupervisorOfNewTenantAsync();

        var building = await CreatedAsync(await supervisor.PostAsJsonAsync("/api/locations", new { name = "Main building" }));
        var floor = await CreatedAsync(await supervisor.PostAsJsonAsync("/api/locations", new { name = "Floor 1", parentId = building }));
        var room = await CreatedAsync(await supervisor.PostAsJsonAsync("/api/locations", new { name = "Room 101", parentId = floor }));

        var tooDeep = await supervisor.PostAsJsonAsync("/api/locations", new { name = "Cupboard", parentId = room });
        Assert.Equal("location.too_deep", await FieldCodeAsync(tooDeep, "parentId"));

        var rows = await supervisor.GetFromJsonAsync<JsonElement>("/api/locations");
        var parents = rows.EnumerateArray().ToDictionary(r => r.GetProperty("id").GetGuid(), r => r.GetProperty("parentId"));
        Assert.Equal(JsonValueKind.Null, parents[building].ValueKind);
        Assert.Equal(building, parents[floor].GetGuid());
        Assert.Equal(floor, parents[room].GetGuid());
    }

    [Fact]
    public async Task Location_names_are_unique_among_siblings_only()
    {
        var supervisor = await SupervisorOfNewTenantAsync();
        var first = await CreatedAsync(await supervisor.PostAsJsonAsync("/api/locations", new { name = "North wing" }));
        var second = await CreatedAsync(await supervisor.PostAsJsonAsync("/api/locations", new { name = "South wing" }));

        await supervisor.PostAsJsonAsync("/api/locations", new { name = "Floor 1", parentId = first });
        Assert.Equal(HttpStatusCode.Created, (await supervisor.PostAsJsonAsync("/api/locations", new { name = "Floor 1", parentId = second })).StatusCode);
        Assert.Equal("location.name_taken", await FieldCodeAsync(
            await supervisor.PostAsJsonAsync("/api/locations", new { name = "floor 1", parentId = first }), "name"));
        Assert.Equal("location.name_taken", await FieldCodeAsync(
            await supervisor.PostAsJsonAsync("/api/locations", new { name = "NORTH WING" }), "name"));
    }

    [Fact]
    public async Task Another_tenants_location_cannot_be_a_parent_or_be_changed()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var a = await TestData.ClientAsAsync(factory, t.UsersA[UserRole.Supervisor]);
        var b = await TestData.ClientAsAsync(factory, t.UsersB[UserRole.Supervisor]);
        var buildingOfA = await CreatedAsync(await a.PostAsJsonAsync("/api/locations", new { name = "Tower A" }));

        var foreignParent = await b.PostAsJsonAsync("/api/locations", new { name = "Sneaky floor", parentId = buildingOfA });
        Assert.Equal("location.parent_invalid", await FieldCodeAsync(foreignParent, "parentId"));

        var url = $"/api/locations/{buildingOfA}";
        Assert.Equal(HttpStatusCode.NotFound, (await b.PutAsJsonAsync(url, new { name = "Mine now" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.PostAsync($"{url}/deactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.DeleteAsync(url)).StatusCode);
        Assert.Empty((await b.GetFromJsonAsync<JsonElement>("/api/locations")).EnumerateArray());
    }

    [Fact]
    public async Task A_place_with_children_cannot_be_deleted_and_an_inactive_place_hides_its_subtree()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var supervisor = await TestData.ClientAsAsync(factory, t.UsersA[UserRole.Supervisor]);
        var requester = await TestData.ClientAsAsync(factory, t.UsersA[UserRole.Requester]);
        var building = await CreatedAsync(await supervisor.PostAsJsonAsync("/api/locations", new { name = "Annex" }));
        var floor = await CreatedAsync(await supervisor.PostAsJsonAsync("/api/locations", new { name = "Ground", parentId = building }));

        var refused = await supervisor.DeleteAsync($"/api/locations/{building}");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("location.has_children", (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        await supervisor.PostAsync($"/api/locations/{building}/deactivate", null);
        Assert.Empty((await requester.GetFromJsonAsync<JsonElement>("/api/locations")).EnumerateArray()); // the floor too
        Assert.Equal(2, (await supervisor.GetFromJsonAsync<JsonElement>("/api/locations?includeInactive=true")).GetArrayLength());

        Assert.Equal(HttpStatusCode.NoContent, (await supervisor.DeleteAsync($"/api/locations/{floor}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await supervisor.DeleteAsync($"/api/locations/{building}")).StatusCode);
    }

    // ---- Helpers ----

    private async Task<HttpClient> SupervisorOfNewTenantAsync()
    {
        var tenant = await TestData.CreateTenantAsync(factory.Services);
        return await TestData.ClientAsAsync(factory, await TestData.CreateUserAsync(factory.Services, tenant.Id, UserRole.Supervisor));
    }

    private static async Task<Guid> CreateTenantAsync(HttpClient admin, bool? addDefaults)
    {
        var code = TestData.Unique();
        var body = new Dictionary<string, object?>
        {
            ["name"] = $"Tenant {code}", ["code"] = code, ["defaultLanguage"] = "ar", ["timeZone"] = "Asia/Riyadh",
            ["firstSupervisor"] = new
            {
                displayName = "First Boss", userName = $"{code}.boss", email = $"boss@{code}.example", password = "First#Boss1",
            },
        };
        if (addDefaults is { } value) body["addDefaultCategories"] = value;
        return await CreatedAsync(await admin.PostAsJsonAsync("/api/platform/tenants", body));
    }

    private static async Task<Guid> CreatedAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static string[] Names(JsonElement list) => [.. list.EnumerateArray().Select(c => c.GetProperty("name").GetString()!)];

    private static async Task<string?> FieldCodeAsync(HttpResponseMessage response, string field) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").GetProperty(field)[0].GetString();
}
