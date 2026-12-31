using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Artex.Api.Tests;

[Collection("database")]
public class TaskListTests(ArtexApp app)
{
    static async Task<Guid> Project(HttpClient client) =>
        (await client.PostAsJsonAsync("/projects", new { name = "Shop", estimateOn = true }).Read()).Id();

    static async Task<Guid> Add(HttpClient client, Guid projectId, object task) =>
        (await client.PostAsJsonAsync($"/projects/{projectId}/tasks", task).Read()).Id();

    static Task<JsonElement> List(HttpClient client, Guid projectId, string query = "") => client.GetAsync($"/projects/{projectId}/tasks?{query}").Read();

    static IEnumerable<string?> Titles(JsonElement page) => page.GetProperty("items").EnumerateArray().Select(t => t.GetProperty("title").GetString());

    [Fact]
    public async Task List_shows_the_tasks_of_one_project_in_pages()
    {
        var userId = Guid.NewGuid();
        var client = await app.SignIn("Ani", userId);
        var project = await Project(client);
        Assert.Equal(0, (await List(client, project)).GetProperty("total").GetInt32());
        var parent = await Add(client, project, new { title = "A", estimateHours = 2, assignedToId = userId });
        await Task.Delay(5); // version 7 IDs sort by the millisecond
        await Add(client, project, new { title = "B", parentId = parent });
        await Task.Delay(5);
        await Add(client, project, new { title = "C" });
        await Add(client, await Project(client), new { title = "Elsewhere" });

        var first = await List(client, project, "pageSize=2");
        Assert.Equal(3, first.GetProperty("total").GetInt32());
        Assert.Equal(["A", "B"], Titles(first));
        Assert.Equal(["C"], Titles(await List(client, project, "pageSize=2&page=2")));

        var (a, b) = (first.GetProperty("items")[0], first.GetProperty("items")[1]);
        Assert.Equal(("Ani", 2, "New"), (a.GetProperty("assignedTo").GetProperty("name").GetString(), a.GetProperty("estimateHours").GetDecimal(), a.GetProperty("status").GetString()));
        Assert.Equal(parent, b.GetProperty("parentId").GetGuid());

        await client.PatchAsJsonAsync($"/projects/{project}", new { estimateOn = false }).Read();
        Assert.Equal(JsonValueKind.Null, (await List(client, project)).GetProperty("items")[0].GetProperty("estimateHours").ValueKind);
    }

    [Fact]
    public async Task Filters_narrow_the_list_and_work_together()
    {
        var (ani, davit) = (Guid.NewGuid(), Guid.NewGuid());
        var client = await app.SignIn("Ani", ani);
        await (await app.SignIn("Davit", davit)).GetAsync("/projects").Read();
        var project = await Project(client);
        async Task Task(string title, Guid? assignedToId, string status, string? cancelReason = null) =>
            await client.PostAsJsonAsync($"/tasks/{await Add(client, project, new { title, assignedToId })}/status", new { status, cancelReason }).Read();
        await Task("Open", ani, "InProgress");
        await Task("Scope Ani", ani, "Cancelled", "Scope change, doc version 2");
        await Task("Scope Davit", davit, "Cancelled", "Scope change, 100% of it");
        await Task("Duplicate", ani, "Cancelled", "Duplicate");
        async Task<IEnumerable<string?>> Filter(string query) => Titles(await List(client, project, query)).Order();

        Assert.Equal(["Open"], await Filter("status=InProgress"));
        Assert.Equal(["Duplicate", "Open", "Scope Ani"], await Filter($"assignedToId={ani}"));
        Assert.Equal(["Scope Ani", "Scope Davit"], await Filter("cancelReason=scope%20CHANGE"));
        Assert.Equal(["Scope Davit"], await Filter("cancelReason=%25")); // a plain %, not a wildcard
        Assert.Equal(["Scope Ani"], await Filter($"status=Cancelled&cancelReason=scope&assignedToId={ani}"));
        Assert.Empty(await Filter("status=Obsolete"));
        Assert.Empty(await Filter($"assignedToId={Guid.NewGuid()}"));

        var page = await List(client, project, "status=Cancelled&pageSize=1");
        Assert.Equal((1, 3), (page.GetProperty("items").GetArrayLength(), page.GetProperty("total").GetInt32()));
        Assert.Equal("Scope change, doc version 2", page.GetProperty("items")[0].GetProperty("cancelReason").GetString());
    }

    [Theory]
    [InlineData("status=Done")]
    [InlineData("status=99")]
    [InlineData("cancelReason=a%00b")]
    [InlineData("assignedToId=42")]
    [InlineData("page=0")]
    [InlineData("pageSize=101")]
    public async Task Bad_filter_is_rejected(string query)
    {
        var client = await app.SignIn();

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/projects/{await Project(client)}/tasks?{query}")).StatusCode);
    }

    [Fact]
    public async Task List_of_a_deleted_or_unknown_project_is_not_found()
    {
        var client = await app.SignIn();
        var project = await Project(client);
        await client.DeleteAsync($"/projects/{project}");

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/projects/{project}/tasks")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/projects/{Guid.NewGuid()}/tasks")).StatusCode);
    }
}
