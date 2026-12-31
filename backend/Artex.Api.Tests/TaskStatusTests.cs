using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Artex.Api.Tests;

[Collection("database")]
public class TaskStatusTests(ArtexApp app)
{
    static async Task<Guid> Project(HttpClient client) => (await client.PostAsJsonAsync("/projects", new { name = "Shop" }).Read()).Id();

    static async Task<Guid> Add(HttpClient client, Guid projectId, string title, Guid? parentId = null) =>
        (await client.PostAsJsonAsync($"/projects/{projectId}/tasks", new { title, parentId }).Read()).Id();

    static Task<HttpResponseMessage> SetStatus(HttpClient client, Guid id, string status, string? cancelReason = null) =>
        client.PostAsJsonAsync($"/tasks/{id}/status", new { status, cancelReason });

    static Task<HttpResponseMessage> Accept(HttpClient client, Guid id) => client.PostAsync($"/tasks/{id}/accept", null);

    static Task<HttpResponseMessage> Supersede(HttpClient client, Guid id, Guid replacedById) =>
        client.PostAsJsonAsync($"/tasks/{id}/supersede", new { reason = "Replaced in doc version 5", replacedById });

    static async Task<List<JsonElement>> History(HttpClient client, Guid id) =>
        [.. (await client.GetAsync($"/tasks/{id}/history?pageSize=100").Read()).GetProperty("items").EnumerateArray()];

    static string? Text(JsonElement item, string property) => item.GetProperty(property).GetString();

    [Fact]
    public async Task Task_starts_as_new_and_a_cancelled_one_keeps_its_reason_until_it_is_opened_again()
    {
        var client = await app.SignIn();
        var id = await Add(client, await Project(client), "Login");
        Assert.Equal("New", Text(await client.GetAsync($"/tasks/{id}").Read(), "status"));

        await SetStatus(client, id, "InProgress").Read();
        var task = await SetStatus(client, id, "Cancelled", "Dropped by management").Read();
        Assert.Equal(("Cancelled", "Dropped by management"), (Text(task, "status"), Text(task, "cancelReason")));

        task = await SetStatus(client, id, "InProgress").Read();
        Assert.Equal(("InProgress", null), (Text(task, "status"), Text(task, "cancelReason")));

        var history = await History(client, id);
        Assert.Equal(["status changed", "cancelled", "status changed", "created"], history.Select(h => Text(h, "action")));
        Assert.Equal("""{"status":"Cancelled","cancelReason":"Dropped by management"}""", history[1].GetProperty("newValue").GetRawText());
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"status":null}""")]
    [InlineData("""{"status":"Done"}""")]
    [InlineData("""{"status":99}""")]
    [InlineData("""{"status":"Cancelled"}""")]
    [InlineData("""{"status":"Cancelled","cancelReason":" "}""")]
    [InlineData("""{"status":"Cancelled","cancelReason":"a\u0000b"}""")]
    [InlineData("""{"status":"Closed","cancelReason":"Duplicate"}""")]
    public async Task Bad_status_is_rejected(string body)
    {
        var client = await app.SignIn();
        var id = await Add(client, await Project(client), "Login");

        var response = await client.PostAsync($"/tasks/{id}/status", new StringContent(body, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SetStatus(client, id, "Cancelled", new('a', 501))).StatusCode);
        Assert.Single(await History(client, id));
    }

    [Fact]
    public async Task Parent_is_accepted_once_its_children_are_finished()
    {
        var client = await app.SignIn();
        var project = await Project(client);
        var story = await Add(client, project, "Story");
        var parent = await Add(client, project, "Login", story);
        var dev = await Add(client, project, "Dev", parent);
        var qa = await Add(client, project, "QA", parent);

        Assert.Equal(HttpStatusCode.BadRequest, (await Accept(client, dev)).StatusCode); // no children
        await SetStatus(client, dev, "Closed").Read();
        Assert.Equal(HttpStatusCode.BadRequest, (await Accept(client, parent)).StatusCode); // QA is open
        await SetStatus(client, qa, "Obsolete").Read();
        Assert.False((await client.GetAsync($"/tasks/{parent}").Read()).GetProperty("accepted").GetBoolean());

        Assert.True((await Accept(client, parent).Read()).GetProperty("accepted").GetBoolean());
        Assert.True((await Accept(client, story).Read()).GetProperty("accepted").GetBoolean()); // an accepted child is finished
        await Accept(client, parent).Read(); // changes nothing

        Assert.True((await SetStatus(client, parent, "Closed").Read()).GetProperty("accepted").GetBoolean());
        Assert.False((await SetStatus(client, parent, "InProgress").Read()).GetProperty("accepted").GetBoolean());
        Assert.Equal(["status changed", "status changed", "accepted", "created"], (await History(client, parent)).Select(h => Text(h, "action")));

        await SetStatus(client, parent, "Cancelled", "Duplicate").Read();
        Assert.Equal(HttpStatusCode.BadRequest, (await Accept(client, parent)).StatusCode);
    }

    [Fact]
    public async Task Only_a_closed_task_is_superseded_by_another_task_of_the_project()
    {
        var client = await app.SignIn();
        var project = await Project(client);
        var old = await Add(client, project, "Pay by card");
        var replacement = await Add(client, project, "Pay by link");
        var elsewhere = await Add(client, await Project(client), "Elsewhere");

        Assert.Equal(HttpStatusCode.BadRequest, (await Supersede(client, old, replacement)).StatusCode);
        await SetStatus(client, old, "Closed").Read();
        foreach (var other in new[] { old, elsewhere, Guid.NewGuid() })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await Supersede(client, old, other)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/tasks/{old}/supersede", new { reason = " ", replacedById = replacement })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/tasks/{old}/supersede", new { reason = "Replaced" })).StatusCode);

        var task = await Supersede(client, old, replacement).Read();
        Assert.Equal(("Closed", "Replaced in doc version 5"), (Text(task, "status"), Text(task, "supersededReason")));
        Assert.Equal(("Pay by link", replacement), (Text(task.GetProperty("supersededBy"), "title"), task.GetProperty("supersededBy").Id()));

        task = await SetStatus(client, old, "Cancelled", "Duplicate").Read();
        Assert.Null(Text(task, "supersededReason"));
        Assert.Equal(JsonValueKind.Null, task.GetProperty("supersededBy").ValueKind);
        Assert.Equal(["cancelled", "created", "linked", "status changed", "superseded"], (await History(client, old)).Select(h => Text(h, "action")).Order());
    }

    [Fact]
    public async Task Superseded_task_is_linked_once_to_the_task_that_replaces_it()
    {
        var client = await app.SignIn();
        var project = await Project(client);
        var replacement = await Add(client, project, "Pay by link");
        async Task<List<(string?, Guid)>> Links(Guid id) =>
            [.. (await client.GetAsync($"/tasks/{id}").Read()).GetProperty("links").GetProperty("items").EnumerateArray().Select(l => (Text(l, "type"), l.GetProperty("task").Id()))];
        async Task<Guid> Closed()
        {
            var id = await Add(client, project, "Pay by card");
            await SetStatus(client, id, "Closed").Read();
            return id;
        }

        var old = await Closed();
        await Task.WhenAll(Supersede(client, old, replacement).Read(), Supersede(client, old, replacement).Read());
        Assert.Equal([("RelatedTo", replacement)], await Links(old));
        Assert.Equal([("RelatedTo", old)], await Links(replacement));
        Assert.Equal(["created", "linked", "status changed", "superseded"], (await History(client, old)).Select(h => Text(h, "action")).Order());
        Assert.Equal(["created", "linked"], (await History(client, replacement)).Select(h => Text(h, "action")).Order());

        // A link that a person made before counts too, from either side; a blocked-by link does not.
        foreach (var (type, fromOld, expected) in new[] { ("RelatedTo", true, 1), ("RelatedTo", false, 1), ("BlockedBy", true, 2) })
        {
            old = await Closed();
            var (from, to) = fromOld ? (old, replacement) : (replacement, old);
            await client.PostAsJsonAsync($"/tasks/{from}/links", new { type, taskId = to }).Read();
            await Supersede(client, old, replacement).Read();
            var links = await Links(old);
            Assert.Equal(expected, links.Count);
            Assert.Contains(("RelatedTo", replacement), links);
        }

        // A rejected call adds no link.
        var open = await Add(client, project, "Open");
        Assert.Equal(HttpStatusCode.BadRequest, (await Supersede(client, open, replacement)).StatusCode);
        Assert.Empty(await Links(open));
    }

    [Fact]
    public async Task Tasks_that_do_not_exist_or_are_hidden_are_not_found()
    {
        var client = await app.SignIn();
        var project = await Project(client);
        var hidden = await Add(client, project, "Login");
        await client.DeleteAsync($"/projects/{project}");

        foreach (var id in new[] { hidden, Guid.NewGuid() })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await SetStatus(client, id, "Closed")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Accept(client, id)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Supersede(client, id, hidden)).StatusCode);
        }
    }

    [Fact]
    public async Task Reopening_at_the_same_time_never_leaves_a_mark_on_an_open_task()
    {
        var client = await app.SignIn();
        var project = await Project(client);
        var replacement = await Add(client, project, "New");
        for (var round = 0; round < 25; round++)
        {
            var parent = await Add(client, project, "Parent");
            var child = await Add(client, project, "Child", parent);
            await SetStatus(client, child, "Closed").Read();

            var calls = await Task.WhenAll(Supersede(client, child, replacement), SetStatus(client, child, "InProgress"), Accept(client, parent));

            Assert.All(calls, c => Assert.True(c.StatusCode is HttpStatusCode.OK or HttpStatusCode.BadRequest));
            Assert.Null(Text(await client.GetAsync($"/tasks/{child}").Read(), "supersededReason"));
            var history = await History(client, child);
            for (var i = 0; i < history.Count - 1; i++)
            {
                // The old values of each row are the newest values that the rows before it saved.
                foreach (var old in history[i].GetProperty("oldValue").EnumerateObject())
                {
                    var before = history.Skip(i + 1).Select(h => h.GetProperty("newValue")).FirstOrDefault(v => v.TryGetProperty(old.Name, out _));
                    if (before.ValueKind != JsonValueKind.Undefined) Assert.Equal(before.GetProperty(old.Name).GetRawText(), old.Value.GetRawText());
                }
            }
        }
    }
}
