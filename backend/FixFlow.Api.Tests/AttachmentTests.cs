using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FixFlow.Api.Features.Users;

namespace FixFlow.Api.Tests;

/// <summary>Files on a request (Phase 10, D31): type by content, size and count limits, access, deleting, isolation.</summary>
[Collection("Api")]
public class AttachmentTests(ApiFactory factory)
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5];
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\nhello");

    [Fact]
    public async Task An_upload_is_listed_and_downloads_as_the_same_bytes_for_everyone_involved()
    {
        var a = await SetupAsync(await TestData.CreateTwoTenantsAsync(factory.Services));
        var request = await AssignedAsync(a);

        var uploaded = await UploadAsync(a.Requester, request, Png, "../../leak photo.png", "text/plain");
        Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
        var item = await uploaded.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("leak photo.png", item.GetProperty("fileName").GetString()); // no path parts
        Assert.Equal("image/png", item.GetProperty("contentType").GetString()); // detected, not the client's text/plain
        Assert.Equal(Png.Length, item.GetProperty("size").GetInt64());
        Assert.True(item.GetProperty("canDelete").GetBoolean());

        var list = await a.Technician.GetFromJsonAsync<JsonElement>($"{Url(request)}/attachments");
        Assert.Single(list.EnumerateArray());
        Assert.False(list[0].GetProperty("canDelete").GetBoolean());

        var download = await a.Technician.GetAsync($"{Url(request)}/attachments/{Id(item)}");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(Png, await download.Content.ReadAsByteArrayAsync());
        Assert.Equal("image/png", download.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("nosniff", download.Headers.GetValues("X-Content-Type-Options").Single());

        Assert.Equal(HttpStatusCode.Created, (await UploadAsync(a.Technician, request, Pdf, "report.pdf")).StatusCode);
    }

    [Fact]
    public async Task Only_real_images_and_PDFs_within_the_size_limit_are_accepted()
    {
        var a = await SetupAsync(await TestData.CreateTwoTenantsAsync(factory.Services));
        var request = await CreateAsync(a);

        // A program renamed to .jpg is refused: the first bytes decide, not the name or the declared type.
        var renamed = await UploadAsync(a.Requester, request, Encoding.ASCII.GetBytes("MZ this is not a photo"), "photo.jpg", "image/jpeg");
        Assert.Equal("attachment.type_invalid", await FieldCodeAsync(renamed, "file"));
        Assert.Equal("attachment.empty", await FieldCodeAsync(await UploadAsync(a.Requester, request, [], "empty.png"), "file"));

        var tooBig = new byte[10 * 1024 * 1024 + 1];
        Png.CopyTo(tooBig, 0);
        Assert.Equal("attachment.too_large", await FieldCodeAsync(await UploadAsync(a.Requester, request, tooBig, "big.png"), "file"));

        var noFile = await a.Requester.PostAsync($"{Url(request)}/attachments",
            new MultipartFormDataContent { { new StringContent("hello"), "note" } }); // a form, but no "file" in it
        Assert.Equal("attachment.file_required", await FieldCodeAsync(noFile, "file"));
    }

    [Fact]
    public async Task A_request_takes_at_most_ten_files()
    {
        var a = await SetupAsync(await TestData.CreateTwoTenantsAsync(factory.Services));
        var request = await CreateAsync(a);
        for (var i = 0; i < 10; i++)
            Assert.Equal(HttpStatusCode.Created, (await UploadAsync(a.Requester, request, Png, $"p{i}.png")).StatusCode);

        var eleventh = await UploadAsync(a.Requester, request, Png, "p10.png");
        Assert.Equal(HttpStatusCode.Conflict, eleventh.StatusCode);
        Assert.Equal("attachment.limit_reached", await CodeAsync(eleventh));
    }

    [Fact]
    public async Task Only_the_uploader_deletes_and_the_file_is_gone_afterwards()
    {
        var a = await SetupAsync(await TestData.CreateTwoTenantsAsync(factory.Services));
        var request = await AssignedAsync(a);
        var item = await (await UploadAsync(a.Requester, request, Png, "leak.png")).Content.ReadFromJsonAsync<JsonElement>();
        var url = $"{Url(request)}/attachments/{Id(item)}";

        Assert.Equal(HttpStatusCode.Forbidden, (await a.Supervisor.DeleteAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.Requester.DeleteAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Requester.GetAsync(url)).StatusCode);
        Assert.Empty(Directory.EnumerateFiles(factory.StorageRoot, Id(item).ToString(), SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Other_tenants_and_outsiders_cannot_reach_the_files_and_a_finished_request_takes_no_more()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var a = await SetupAsync(t);
        var request = await CreateAsync(a);
        var item = await (await UploadAsync(a.Requester, request, Png, "leak.png")).Content.ReadFromJsonAsync<JsonElement>();
        var supervisorB = await TestData.ClientAsAsync(factory, t.UsersB[UserRole.Supervisor]);
        var otherRequester = await TestData.ClientAsAsync(factory,
            await TestData.CreateUserAsync(factory.Services, t.A.Id, UserRole.Requester));

        foreach (var outsider in new[] { supervisorB, otherRequester, a.Technician /* not assigned */ })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"{Url(request)}/attachments")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"{Url(request)}/attachments/{Id(item)}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await UploadAsync(outsider, request, Png, "x.png")).StatusCode);
        }

        // Stored under the tenant's own folder.
        Assert.Single(Directory.EnumerateFiles(Path.Combine(factory.StorageRoot, "tenants", t.A.Id.ToString()),
            Id(item).ToString(), SearchOption.AllDirectories));

        await a.Requester.PostAsync($"{Url(request)}/cancel", null);
        Assert.Equal("attachment.not_allowed", await CodeAsync(await UploadAsync(a.Requester, request, Png, "late.png")));
        Assert.Equal(HttpStatusCode.OK, (await a.Requester.GetAsync($"{Url(request)}/attachments/{Id(item)}")).StatusCode);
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

    private static Task<HttpResponseMessage> UploadAsync(
        HttpClient client, JsonElement request, byte[] bytes, string fileName, string contentType = "application/octet-stream")
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return client.PostAsync($"{Url(request)}/attachments", new MultipartFormDataContent { { file, "file", fileName } });
    }

    private static string Url(JsonElement request) => $"/api/requests/{Id(request)}";
    private static Guid Id(JsonElement item) => item.GetProperty("id").GetGuid();

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();

    private static async Task<string?> FieldCodeAsync(HttpResponseMessage response, string field) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").GetProperty(field)[0].GetString();
}
