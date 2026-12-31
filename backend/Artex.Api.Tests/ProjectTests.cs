using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Artex.Api.Tests;

[Collection("database")]
public class ProjectTests(ArtexApp app)
{
    [Fact]
    public async Task Project_is_created_read_and_edited()
    {
        var userId = Guid.NewGuid();
        var client = await app.SignIn("Ani", userId);

        var response = await client.PostAsJsonAsync("/projects", new { name = "Shop", estimateOn = true });
        var project = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal($"/projects/{project.Id()}", response.Headers.Location!.ToString());
        Assert.Equal(7, project.Id().Version);
        Assert.Equal(userId, project.GetProperty("createdBy").Id());
        Assert.Equal("Ani", project.GetProperty("createdBy").GetProperty("name").GetString());

        await client.PatchAsJsonAsync($"/projects/{project.Id()}", new { deadlineOn = true, estimateOn = false }).Read();
        project = await client.GetAsync($"/projects/{project.Id()}").Read();

        Assert.Equal("Shop", project.GetProperty("name").GetString());
        Assert.False(project.GetProperty("estimateOn").GetBoolean());
        Assert.True(project.GetProperty("deadlineOn").GetBoolean());
    }

    [Fact]
    public async Task Deleted_project_is_hidden_but_kept()
    {
        var client = await app.SignIn();
        var id = (await client.PostAsJsonAsync("/projects", new { name = "Old" }).Read()).Id();

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/projects/{id}")).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/projects/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsJsonAsync($"/projects/{id}", new { name = "New" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/projects/{id}")).StatusCode);
        var list = await client.GetAsync("/projects?pageSize=100").Read();
        Assert.DoesNotContain(list.GetProperty("items").EnumerateArray(), p => p.Id() == id);
        await app.Query(async db => Assert.NotNull((await db.Projects.IgnoreQueryFilters().SingleAsync(p => p.Id == id)).DeletedAt));
    }

    [Fact]
    public async Task List_comes_in_pages()
    {
        var client = await app.SignIn();
        for (var i = 0; i < 3; i++) await client.PostAsJsonAsync("/projects", new { name = $"Page {i}" }).Read();

        var first = await client.GetAsync("/projects?pageSize=2").Read();
        var second = await client.GetAsync("/projects?pageSize=2&page=2").Read();

        Assert.True(first.GetProperty("total").GetInt32() >= 3);
        Assert.Equal(2, first.GetProperty("items").GetArrayLength());
        var firstIds = first.GetProperty("items").EnumerateArray().Select(p => p.Id());
        Assert.DoesNotContain(second.GetProperty("items").EnumerateArray(), p => firstIds.Contains(p.Id()));
    }

    [Theory]
    [InlineData("POST", "/projects", "{}")]
    [InlineData("POST", "/projects", """{"name":null}""")]
    [InlineData("POST", "/projects", """{"name":"  "}""")]
    [InlineData("POST", "/projects", """{"name":"a\u0000b"}""")]
    [InlineData("POST", "/projects", """{"name":"a","estimateOn":"yes"}""")]
    [InlineData("GET", "/projects?page=0", null)]
    [InlineData("GET", "/projects?page=2147483647", null)]
    [InlineData("GET", "/projects?pageSize=101", null)]
    public async Task Bad_input_is_rejected(string method, string url, string? body)
    {
        var client = await app.SignIn();

        var response = await client.SendAsync(new(new(method), url)
        {
            Content = body is null ? null : new StringContent(body, Encoding.UTF8, "application/json"),
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Too_long_or_blank_name_is_rejected_on_edit()
    {
        var client = await app.SignIn();
        var id = (await client.PostAsJsonAsync("/projects", new { name = "Shop" }).Read()).Id();

        foreach (var name in new[] { "", new string('a', 201) })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsJsonAsync($"/projects/{id}", new { name })).StatusCode);
        }
    }

    [Fact]
    public async Task User_is_saved_once_and_the_name_is_refreshed()
    {
        var userId = Guid.NewGuid();
        var client = await app.SignIn("Ani", userId);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => client.GetAsync("/projects").Read()));

        await (await app.SignIn("Anna", userId)).GetAsync("/projects").Read();

        await app.Query(async db => Assert.Equal("Anna", (await db.Users.SingleAsync(u => u.ArkosUserId == userId)).DisplayName));
    }
}
