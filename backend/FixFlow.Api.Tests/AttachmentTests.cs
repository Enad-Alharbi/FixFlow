using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FixFlow.Api.Features.Users;

namespace FixFlow.Api.Tests;

/// <summary>Files in conversation messages (D31, D32): type by content, limits, visibility, deleting, isolation.</summary>
[Collection("Api")]
public class AttachmentTests(ApiFactory factory)
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5];
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\nhello");

    [Fact]
    public async Task A_message_is_text_files_or_both_and_files_download_as_the_same_bytes_for_everyone_involved()
    {
        var a = await SetupAsync(await TestData.CreateTwoTenantsAsync(factory.Services));
        var request = await AssignedAsync(a);

        var filesOnly = await SendAsync(a.Requester, request, null, false, (Png, "../../leak photo.png", "text/plain"));
        Assert.Equal(HttpStatusCode.Created, filesOnly.StatusCode);
        var message = await filesOnly.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("", message.GetProperty("body").GetString());
        var item = message.GetProperty("attachments")[0];
        Assert.Equal("leak photo.png", item.GetProperty("fileName").GetString()); // no path parts
        Assert.Equal("image/png", item.GetProperty("contentType").GetString()); // detected, not the client's text/plain
        Assert.Equal(Png.Length, item.GetProperty("size").GetInt64());

        Assert.Equal(HttpStatusCode.Created, (await SendAsync(a.Technician, request, "Report and photo.", false,
            (Pdf, "report.pdf", "application/pdf"), (Png, "after.png", "image/png"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await SendAsync(a.Technician, request, "Text only.", false)).StatusCode);

        var list = await a.Technician.GetFromJsonAsync<JsonElement>($"{Url(request)}/comments");
        Assert.Equal([1, 2, 0], list.EnumerateArray().Select(c => c.GetProperty("attachments").GetArrayLength()));

        var download = await a.Technician.GetAsync($"{Url(request)}/attachments/{Id(item)}");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(Png, await download.Content.ReadAsByteArrayAsync());
        Assert.Equal("image/png", download.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("nosniff", download.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Fact]
    public async Task Only_real_images_and_PDFs_within_the_size_limit_are_accepted_and_one_bad_file_sends_nothing()
    {
        var a = await SetupAsync(await TestData.CreateTwoTenantsAsync(factory.Services));
        var request = await CreateAsync(a);

        // A program renamed to .jpg is refused: the first bytes decide, not the name or the declared type.
        var renamed = await SendAsync(a.Requester, request, "Look", false,
            (Png, "fine.png", "image/png"), (Encoding.ASCII.GetBytes("MZ this is not a photo"), "photo.jpg", "image/jpeg"));
        Assert.Equal("attachment.type_invalid", await FieldCodeAsync(renamed, "files"));
        Assert.Equal("attachment.empty",
            await FieldCodeAsync(await SendAsync(a.Requester, request, null, false, ([], "empty.png", "image/png")), "files"));

        var tooBig = new byte[10 * 1024 * 1024 + 1];
        Png.CopyTo(tooBig, 0);
        Assert.Equal("attachment.too_large",
            await FieldCodeAsync(await SendAsync(a.Requester, request, null, false, (tooBig, "big.png", "image/png")), "files"));
        Assert.Equal("comment.body_invalid", await FieldCodeAsync(await SendAsync(a.Requester, request, "  ", false), "body"));

        // Nothing from the refused messages was kept: no message, no stored file.
        Assert.Empty((await a.Requester.GetFromJsonAsync<JsonElement>($"{Url(request)}/comments")).EnumerateArray());
        Assert.False(Directory.Exists(factory.StorageRoot) // nothing stored yet in this run is fine too
            && Directory.EnumerateFiles(factory.StorageRoot, "*", SearchOption.AllDirectories)
                .Any(f => f.Contains(Id(request).ToString())));
    }

    [Fact]
    public async Task A_request_takes_at_most_ten_files()
    {
        var a = await SetupAsync(await TestData.CreateTwoTenantsAsync(factory.Services));
        var request = await CreateAsync(a);
        var ten = Enumerable.Range(0, 10).Select(i => (Png, $"p{i}.png", "image/png")).ToArray();
        Assert.Equal(HttpStatusCode.Created, (await SendAsync(a.Requester, request, null, false, ten)).StatusCode);

        var eleventh = await SendAsync(a.Requester, request, "One more", false, (Png, "p10.png", "image/png"));
        Assert.Equal(HttpStatusCode.Conflict, eleventh.StatusCode);
        Assert.Equal("attachment.limit_reached", await CodeAsync(eleventh));
    }

    [Fact]
    public async Task Files_follow_their_message_internal_ones_stay_hidden_and_deleting_the_message_removes_them()
    {
        var a = await SetupAsync(await TestData.CreateTwoTenantsAsync(factory.Services));
        var request = await AssignedAsync(a);
        var note = await (await SendAsync(a.Technician, request, "Old valve.", true, (Png, "valve.png", "image/png")))
            .Content.ReadFromJsonAsync<JsonElement>();
        var fileId = Id(note.GetProperty("attachments")[0]);
        var url = $"{Url(request)}/attachments/{fileId}";

        Assert.Equal(HttpStatusCode.NotFound, (await a.Requester.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await a.Supervisor.GetAsync(url)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await a.Technician.DeleteAsync($"{Url(request)}/comments/{Id(note)}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Technician.GetAsync(url)).StatusCode);
        var shown = (await a.Technician.GetFromJsonAsync<JsonElement>($"{Url(request)}/comments"))[0];
        Assert.Equal(0, shown.GetProperty("attachments").GetArrayLength());
        Assert.Empty(Directory.EnumerateFiles(factory.StorageRoot, fileId.ToString(), SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Other_tenants_and_outsiders_cannot_reach_the_files_and_a_finished_request_takes_no_more()
    {
        var t = await TestData.CreateTwoTenantsAsync(factory.Services);
        var a = await SetupAsync(t);
        var request = await CreateAsync(a);
        var message = await (await SendAsync(a.Requester, request, null, false, (Png, "leak.png", "image/png")))
            .Content.ReadFromJsonAsync<JsonElement>();
        var item = message.GetProperty("attachments")[0];
        var supervisorB = await TestData.ClientAsAsync(factory, t.UsersB[UserRole.Supervisor]);
        var otherRequester = await TestData.ClientAsAsync(factory,
            await TestData.CreateUserAsync(factory.Services, t.A.Id, UserRole.Requester));

        foreach (var outsider in new[] { supervisorB, otherRequester, a.Technician /* not assigned */ })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"{Url(request)}/attachments/{Id(item)}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,
                (await SendAsync(outsider, request, null, false, (Png, "x.png", "image/png"))).StatusCode);
        }

        // Stored under the tenant's own folder.
        Assert.Single(Directory.EnumerateFiles(Path.Combine(factory.StorageRoot, "tenants", t.A.Id.ToString()),
            Id(item).ToString(), SearchOption.AllDirectories));

        await a.Requester.PostAsync($"{Url(request)}/cancel", null);
        Assert.Equal("comment.not_allowed",
            await CodeAsync(await SendAsync(a.Requester, request, null, false, (Png, "late.png", "image/png"))));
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

    /// <summary>A conversation message as the app sends it: multipart with "body", "internal" and any "files".</summary>
    private static Task<HttpResponseMessage> SendAsync(
        HttpClient client, JsonElement request, string? body, bool @internal,
        params (byte[] Bytes, string Name, string Type)[] files)
    {
        var form = new MultipartFormDataContent { { new StringContent(@internal ? "true" : "false"), "internal" } };
        if (body is not null) form.Add(new StringContent(body), "body");
        foreach (var (bytes, name, type) in files)
        {
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue(type);
            form.Add(file, "files", name);
        }
        return client.PostAsync($"{Url(request)}/comments", form);
    }

    private static string Url(JsonElement request) => $"/api/requests/{Id(request)}";
    private static Guid Id(JsonElement item) => item.GetProperty("id").GetGuid();

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();

    private static async Task<string?> FieldCodeAsync(HttpResponseMessage response, string field) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").GetProperty(field)[0].GetString();
}
