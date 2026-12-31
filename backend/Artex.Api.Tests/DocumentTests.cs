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

    internal static Task<HttpResponseMessage> Upload(HttpClient client, string url, string fileName, byte[] file) =>
        client.PostAsync(url, new MultipartFormDataContent { { new ByteArrayContent(file), "file", fileName } });

    internal static async Task<Guid> NewProject(HttpClient client) => (await client.PostAsJsonAsync("/projects", new { name = "Shop" }).Read()).Id();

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

    [Fact]
    public async Task Uploading_again_adds_a_version_and_keeps_the_earlier_file()
    {
        var client = await app.SignIn("Ani");
        var project = await NewProject(client);
        var first = await Upload(client, $"/projects/{project}/documents", "scope.pdf", Pdf);
        var document = (await first.Content.ReadFromJsonAsync<JsonElement>()).Id();

        var second = await Upload(await app.SignIn("Bob"), $"/documents/{document}/versions", "scope new.docx", Docx);

        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        var saved = Assert.Single((await client.GetAsync($"/projects/{project}/documents").Read()).GetProperty("items").EnumerateArray());
        Assert.Equal((await second.Content.ReadFromJsonAsync<JsonElement>()).GetRawText(), saved.GetRawText());
        Assert.Equal("scope", saved.GetProperty("name").GetString());
        Assert.Equal([(2, "scope new.docx", "Bob"), (1, "scope.pdf", "Ani")], saved.GetProperty("versions").EnumerateArray().Select(v =>
            (v.GetProperty("number").GetInt32(), v.GetProperty("fileName").GetString(), v.GetProperty("uploadedBy").GetProperty("name").GetString())));
        Assert.Equal(Pdf, await client.GetByteArrayAsync(first.Headers.Location));
        Assert.Equal(Docx, await client.GetByteArrayAsync(second.Headers.Location));
        var newId = saved.GetProperty("versions")[0].Id();
        await app.Query(async db => Assert.Equal("created", (await db.History.SingleAsync(h => h.ItemId == newId)).Action));
    }

    [Fact]
    public async Task Versions_uploaded_at_once_each_get_their_own_number()
    {
        var client = await app.SignIn();
        var project = await NewProject(client);
        var document = (await Upload(client, $"/projects/{project}/documents", "scope.pdf", Pdf).Read()).Id();

        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Upload(client, $"/documents/{document}/versions", "scope.pdf", Pdf).Read()));

        var saved = (await client.GetAsync($"/projects/{project}/documents").Read()).GetProperty("items")[0];
        Assert.Equal(Enumerable.Range(1, 11).Reverse(), saved.GetProperty("versions").EnumerateArray().Select(v => v.GetProperty("number").GetInt32()));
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
        var document = (await Upload(client, $"/projects/{project}/documents", "scope.pdf", Pdf).Read()).Id();

        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(client, $"/projects/{project}/documents", fileName, file)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(client, $"/documents/{document}/versions", fileName, file)).StatusCode);

        var list = await client.GetAsync($"/projects/{project}/documents").Read();
        Assert.Equal(1, list.GetProperty("total").GetInt32());
        Assert.Equal(1, list.GetProperty("items")[0].GetProperty("versions").GetArrayLength());
    }

    [Fact]
    public async Task Documents_of_a_hidden_or_unknown_project_are_not_found()
    {
        var client = await app.SignIn();
        var project = await NewProject(client);
        var response = await Upload(client, $"/projects/{project}/documents", "scope.pdf", Pdf);
        var file = response.Headers.Location;
        var document = (await response.Content.ReadFromJsonAsync<JsonElement>()).Id();
        await client.DeleteAsync($"/projects/{project}");

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(file)).StatusCode);
        foreach (var id in new[] { document, Guid.NewGuid() })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await Upload(client, $"/documents/{id}/versions", "scope.pdf", Pdf)).StatusCode);
        }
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
        Assert.Equal(HttpStatusCode.Unauthorized, (await Upload(client, $"/documents/{Guid.NewGuid()}/versions", "scope.pdf", Pdf)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"/document-versions/{Guid.NewGuid()}/file")).StatusCode);
    }
}
