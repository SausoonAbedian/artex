using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Artex.Api.Documents;
using Microsoft.EntityFrameworkCore;

namespace Artex.Api.Tests;

[Collection("database")]
public class DocumentTests(ArtexApp app)
{
    static readonly byte[] Pdf = [.. "%PDF-1.4\n"u8, .. new byte[5000]];
    static readonly byte[] Docx = [.. "PK\u0003\u0004"u8, .. new byte[5000]];

    static Task<HttpResponseMessage> Upload(HttpClient client, string url, string fileName, byte[] file) =>
        client.PostAsync(url, new MultipartFormDataContent { { new ByteArrayContent(file), "file", fileName } });

    static async Task<Guid> NewProject(HttpClient client) => (await client.PostAsJsonAsync("/projects", new { name = "Shop" }).Read()).Id();

    [Fact]
    public async Task Uploaded_file_is_listed_and_comes_back_unchanged()
    {
        var userId = Guid.NewGuid();
        var client = await app.SignIn("Ani", userId);
        var project = await NewProject(client);

        var response = await Upload(client, $"/projects/{project}/documents", "Պահանջներ v1.PDF", Pdf);
        await Upload(client, $"/projects/{project}/documents", "../C:\\docs\\scope.docx", Docx).Read();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var list = (await client.GetAsync($"/projects/{project}/documents").Read()).GetProperty("items");
        Assert.Equal(["scope", "Պահանջներ v1"], list.EnumerateArray().Select(d => d.GetProperty("name").GetString()));
        Assert.Equal((await response.Content.ReadFromJsonAsync<JsonElement>()).GetRawText(), list[1].GetRawText());
        var version = Assert.Single(list[1].GetProperty("versions").EnumerateArray());
        Assert.Equal((1, "Pdf", userId), (version.GetProperty("number").GetInt32(), version.GetProperty("fileType").GetString(), version.GetProperty("uploadedBy").Id()));

        var file = await client.GetAsync(response.Headers.Location);
        Assert.Equal(Pdf, await file.Content.ReadAsByteArrayAsync());
        Assert.Equal("application/pdf", file.Content.Headers.ContentType!.MediaType);
        Assert.Equal(("attachment", "Պահանջներ v1.PDF"), (file.Content.Headers.ContentDisposition!.DispositionType, file.Content.Headers.ContentDisposition.FileNameStar));
        await app.Query(async db => Assert.Equal(["document", "document version"],
            await db.History.Where(h => h.ItemId == list[1].Id() || h.ItemId == version.Id()).Select(h => h.ItemType).Order().ToListAsync()));
    }

    public static TheoryData<string, byte[]> BadFiles => new()
    {
        { "empty.pdf", [] },
        { "page.html", Pdf },
        { "page.pdf", [.. "<script>"u8] },
        { "sheet.xlsx", Docx },
        { "password.docx", [0xD0, 0xCF, 0x11, 0xE0] },
        { "wrong.docx", Pdf },
        { "docs/.pdf", Pdf },
        { new string('a', 252) + ".pdf", Pdf },
        { "large.pdf", [.. "%PDF-"u8, .. new byte[DocumentText.MaxFileBytes]] },
    };

    [Theory]
    [MemberData(nameof(BadFiles), DisableDiscoveryEnumeration = true)]
    public async Task Bad_file_is_refused_and_not_saved(string fileName, byte[] file)
    {
        var client = await app.SignIn();
        var project = await NewProject(client);

        var response = await Upload(client, $"/projects/{project}/documents", fileName, file);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, (await client.GetAsync($"/projects/{project}/documents").Read()).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Documents_of_a_hidden_or_unknown_project_are_not_found()
    {
        var client = await app.SignIn();
        var project = await NewProject(client);
        var file = (await Upload(client, $"/projects/{project}/documents", "scope.pdf", Pdf)).Headers.Location;
        await client.DeleteAsync($"/projects/{project}");

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(file)).StatusCode);
        foreach (var id in new[] { project, Guid.NewGuid() })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/projects/{id}/documents")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Upload(client, $"/projects/{id}/documents", "scope.pdf", Pdf)).StatusCode);
        }
    }

    [Fact]
    public async Task Upload_and_download_need_a_login()
    {
        var client = app.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await Upload(client, $"/projects/{Guid.NewGuid()}/documents", "scope.pdf", Pdf)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"/document-versions/{Guid.NewGuid()}/file")).StatusCode);
    }
}
