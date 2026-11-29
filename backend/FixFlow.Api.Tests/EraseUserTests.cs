using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FixFlow.Api.Features.Users;
using FixFlow.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FixFlow.Api.Tests;

/// <summary>Permanent user delete (CLAUDE.md §7.4, ADR 0006): Platform Admin only, soft-deleted users only, anonymized.</summary>
[Collection("Api")]
public class EraseUserTests(ApiFactory factory) : IAsyncLifetime
{
    private HttpClient _admin = null!;

    public async Task InitializeAsync() =>
        _admin = await TestData.ClientAsAsync(factory, await TestData.CreateUserAsync(factory.Services, null, UserRole.PlatformAdmin));

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Erasing_wipes_personal_data_frees_the_email_and_keeps_the_row()
    {
        var tenant = await TestData.CreateTenantAsync(factory.Services);
        var (id, name) = await CreateThroughApiAsync(tenant.Id);
        var url = $"/api/platform/tenants/{tenant.Id}/users/{id}";
        Assert.Equal(HttpStatusCode.OK, (await _admin.DeleteAsync(url)).StatusCode);

        var wrong = await _admin.PostAsJsonAsync($"{url}/erase", new { confirmUserName = "someone-else" });
        Assert.Equal("user.confirmation_mismatch",
            (await wrong.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").GetProperty("confirmUserName")[0].GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await _admin.PostAsJsonAsync($"{url}/erase", new { confirmUserName = name.ToUpperInvariant() })).StatusCode);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FixFlowDbContext>();
            var row = await db.Users.AsNoTracking().SingleAsync(u => u.Id == id);
            Assert.NotNull(row.ErasedAt);
            Assert.Equal(("Deleted user", null, null, null), (row.DisplayName, row.Email, row.PhoneNumber, row.PasswordHash));
            Assert.DoesNotContain(name, row.UserName!);
            Assert.Equal(0, await db.RefreshTokens.CountAsync(t => t.UserId == id));

            // Earlier entries keep who/what/when but lose the personal before/after values; the erasure has none.
            var entries = await db.PlatformAuditEntries.Where(e => e.TargetId == id).ToListAsync();
            Assert.Contains(entries, e => e.Action == "user.created");
            Assert.Contains(entries, e => e.Action == "user.erased");
            Assert.All(entries, e => Assert.Null(e.Changes));
        }

        // Gone from every view and action, cannot sign in, and the email and username are free again.
        Assert.Equal(HttpStatusCode.NotFound, (await _admin.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _admin.PostAsync($"{url}/restore", null)).StatusCode);
        var deleted = await _admin.GetFromJsonAsync<JsonElement>($"/api/platform/tenants/{tenant.Id}/users?deleted=true");
        Assert.Equal(0, deleted.GetProperty("totalCount").GetInt32());
        Assert.Equal(HttpStatusCode.Unauthorized, (await TestData.SignInAsync(TestData.Client(factory), name)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await CreateAsync(tenant.Id, name)).StatusCode);
    }

    [Fact]
    public async Task Only_a_soft_deleted_user_of_that_tenant_can_be_erased()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var active = t.UsersA[UserRole.Requester];

        var notDeleted = await _admin.PostAsJsonAsync($"/api/platform/tenants/{t.A.Id}/users/{active.Id}/erase", new { confirmUserName = active.UserName });
        Assert.Equal(HttpStatusCode.Conflict, notDeleted.StatusCode);
        Assert.Equal("user.not_deleted", (await notDeleted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        await TestData.UpdateUserAsync(factory.Services, active.Id, u => u.IsDeleted = true);
        var wrongTenant = await _admin.PostAsJsonAsync($"/api/platform/tenants/{t.B.Id}/users/{active.Id}/erase", new { confirmUserName = active.UserName });
        Assert.Equal(HttpStatusCode.NotFound, wrongTenant.StatusCode);
    }

    [Fact]
    public async Task A_Supervisor_can_never_erase()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var target = t.UsersA[UserRole.Technician];
        await TestData.UpdateUserAsync(factory.Services, target.Id, u => u.IsDeleted = true);
        var supervisor = await TestData.ClientAsAsync(factory, t.UsersA[UserRole.Supervisor]);
        var body = new { confirmUserName = target.UserName };

        Assert.Equal(HttpStatusCode.Forbidden,
            (await supervisor.PostAsJsonAsync($"/api/platform/tenants/{t.A.Id}/users/{target.Id}/erase", body)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await supervisor.PostAsJsonAsync($"/api/users/{target.Id}/erase", body)).StatusCode);

        await using var scope = factory.Services.CreateAsyncScope();
        Assert.Null((await scope.ServiceProvider.GetRequiredService<FixFlowDbContext>().Users.AsNoTracking().SingleAsync(u => u.Id == target.Id)).ErasedAt);
    }

    private Task<HttpResponseMessage> CreateAsync(Guid tenantId, string name) =>
        _admin.PostAsJsonAsync($"/api/platform/tenants/{tenantId}/users", new
        {
            displayName = "Omar Fixit", userName = name, email = $"{name}@example.com", phone = "+966500000001",
            role = "Technician", password = TestData.Password,
        });

    private async Task<(Guid Id, string Name)> CreateThroughApiAsync(Guid tenantId)
    {
        var name = TestData.Unique("e");
        var response = await CreateAsync(tenantId, name);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await TestData.SignInAsync(TestData.Client(factory), name); // leaves a refresh token to clean up
        return (id, name);
    }
}
