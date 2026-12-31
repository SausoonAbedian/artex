using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Artex.Api.Tests;

[Collection("database")]
public class TaskLinkTests(ArtexApp app)
{
    static async Task<Guid> Project(HttpClient client) => (await client.PostAsJsonAsync("/projects", new { name = "Shop" }).Read()).Id();

    static async Task<Guid> Add(HttpClient client, Guid projectId, string title) =>
        (await client.PostAsJsonAsync($"/projects/{projectId}/tasks", new { title }).Read()).Id();

    static Task<HttpResponseMessage> Link(HttpClient client, Guid id, string type, Guid taskId) =>
        client.PostAsJsonAsync($"/tasks/{id}/links", new { type, taskId });

    static async Task<List<(string? Type, Guid Task, string? Title)>> Links(HttpClient client, Guid id, string page = "") =>
        [.. (await client.GetAsync($"/tasks/{id}{page}").Read()).GetProperty("links").GetProperty("items").EnumerateArray()
            .Select(l => (l.GetProperty("type").GetString(), l.GetProperty("task").Id(), l.GetProperty("task").GetProperty("title").GetString()))];

    [Fact]
    public async Task Both_tasks_show_the_link_until_it_is_removed()
    {
        var client = await app.SignIn();
        var project = await Project(client);
        var (dev, qa, docs) = (await Add(client, project, "Dev"), await Add(client, project, "QA"), await Add(client, project, "Docs"));

        var blocked = await Link(client, qa, "BlockedBy", dev).Read();
        await Link(client, qa, "RelatedTo", docs).Read();

        Assert.Equal(("BlockedBy", dev), (blocked.GetProperty("type").GetString(), blocked.GetProperty("task").Id()));
        Assert.Equal([("BlockedBy", dev, "Dev"), ("RelatedTo", docs, "Docs")], await Links(client, qa));
        Assert.Equal([("RelatedTo", docs, "Docs")], await Links(client, qa, "?pageSize=1&page=2"));
        Assert.Equal([("Blocks", qa, "QA")], await Links(client, dev));
        Assert.Equal([("RelatedTo", qa, "QA")], await Links(client, docs));

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/links/{blocked.Id()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/links/{blocked.Id()}")).StatusCode);
        Assert.Empty(await Links(client, dev));
        Assert.Equal([("RelatedTo", docs, "Docs")], await Links(client, qa));
    }

    [Fact]
    public async Task Adding_and_removing_a_link_adds_a_history_row_to_both_tasks()
    {
        var client = await app.SignIn();
        var project = await Project(client);
        var (dev, qa) = (await Add(client, project, "Dev"), await Add(client, project, "QA"));

        var link = await Link(client, qa, "BlockedBy", dev).Read();
        await client.DeleteAsync($"/links/{link.Id()}");

        foreach (var (task, field, other) in new[] { (qa, "blockedBy", dev), (dev, "blocks", qa) })
        {
            var history = (await client.GetAsync($"/tasks/{task}/history").Read()).GetProperty("items").EnumerateArray()
                .Select(h => (h.GetProperty("action").GetString(), h.GetProperty("oldValue").GetRawText(), h.GetProperty("newValue").GetRawText())).ToList();
            var (none, some) = ($$"""{"{{field}}":null}""", $$"""{"{{field}}":"{{other}}"}""");
            Assert.Equal([("unlinked", some, none), ("linked", none, some)], history[..2]);
        }
    }

    [Fact]
    public async Task Wrong_links_are_rejected()
    {
        var client = await app.SignIn();
        var project = await Project(client);
        var (a, b, c) = (await Add(client, project, "A"), await Add(client, project, "B"), await Add(client, project, "C"));
        var elsewhere = await Add(client, await Project(client), "Elsewhere");
        await Link(client, a, "BlockedBy", b).Read();
        await Link(client, b, "BlockedBy", c).Read();
        await Link(client, a, "RelatedTo", b).Read();

        foreach (var (from, type, to) in new[]
        {
            (a, "RelatedTo", a), (a, "BlockedBy", a), (a, "RelatedTo", elsewhere), (a, "RelatedTo", Guid.NewGuid()),
            (a, "BlockedBy", b), (a, "RelatedTo", b), (b, "RelatedTo", a),
            (b, "BlockedBy", a), (c, "BlockedBy", a),
            (a, "Blocks", c), (a, "7", c), (a, "", c),
        })
        {
            Assert.Equal((from, type, to, HttpStatusCode.BadRequest), (from, type, to, (await Link(client, from, type, to)).StatusCode));
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/tasks/{a}/links", new { type = 7, taskId = c })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/tasks/{a}/links", new { taskId = c })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/tasks/{a}/links", new { type = "RelatedTo" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Link(client, Guid.NewGuid(), "RelatedTo", a)).StatusCode);
        Assert.Equal(2, (await Links(client, a)).Count);
    }

    [Fact]
    public async Task Links_of_a_hidden_project_are_not_found()
    {
        var client = await app.SignIn();
        var project = await Project(client);
        var (a, b) = (await Add(client, project, "A"), await Add(client, project, "B"));
        var link = await Link(client, a, "RelatedTo", b).Read();
        await client.DeleteAsync($"/projects/{project}");

        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/links/{link.Id()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Link(client, a, "BlockedBy", b)).StatusCode);
        await app.Query(async db => Assert.True(await db.TaskLinks.IgnoreQueryFilters().AnyAsync(l => l.Id == link.Id())));
    }

    [Fact]
    public async Task Links_at_once_never_make_a_loop_or_a_double_and_a_link_is_removed_once()
    {
        var client = await app.SignIn();
        var project = await Project(client);
        for (var round = 0; round < 25; round++)
        {
            var (a, b) = (await Add(client, project, "A"), await Add(client, project, "B"));
            foreach (var type in new[] { "BlockedBy", "RelatedTo" })
            {
                var links = await Task.WhenAll(Link(client, a, type, b), Link(client, b, type, a));
                Assert.Equal([HttpStatusCode.Created, HttpStatusCode.BadRequest], links.Select(l => l.StatusCode).Order());

                var link = (await links.Single(l => l.IsSuccessStatusCode).Content.ReadFromJsonAsync<JsonElement>()).Id();
                var deletes = await Task.WhenAll(client.DeleteAsync($"/links/{link}"), client.DeleteAsync($"/links/{link}"));
                Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.NotFound], deletes.Select(d => d.StatusCode).Order());
            }
        }
    }
}
