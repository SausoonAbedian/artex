using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Artex.Api.Tests;

[Collection("database")]
public class HistoryTests(ArtexApp app)
{
    static async Task<List<JsonElement>> History(HttpClient client, Guid taskId) =>
        [.. (await client.GetAsync($"/tasks/{taskId}/history?pageSize=100").Read()).GetProperty("items").EnumerateArray()];

    [Fact]
    public async Task Every_change_to_a_task_adds_a_row()
    {
        var (aniId, davitId) = (Guid.NewGuid(), Guid.NewGuid());
        var ani = await app.SignIn("Ani", aniId);
        var davit = await app.SignIn("Davit", davitId);
        var project = (await ani.PostAsJsonAsync("/projects", new { name = "Shop", priorityOn = true }).Read()).Id();
        var parent = (await ani.PostAsJsonAsync($"/projects/{project}/tasks", new { title = "Parent" }).Read()).Id();
        var task = (await ani.PostAsJsonAsync($"/projects/{project}/tasks", new { title = "Login" }).Read()).Id();

        await davit.PatchAsJsonAsync($"/tasks/{task}", new { title = "Sign in", priority = "High" }).Read();
        await davit.PatchAsJsonAsync($"/tasks/{task}", new { parentId = parent }).Read();

        var history = await History(ani, task);
        Assert.Equal(["moved", "edited", "created"], history.Select(h => h.GetProperty("action").GetString()));
        Assert.Equal([davitId, davitId, aniId], history.Select(h => h.GetProperty("user").Id()));
        Assert.Equal($$"""{"parentId":"{{parent}}"}""", history[0].GetProperty("newValue").GetRawText());
        Assert.Equal("""{"parentId":null}""", history[0].GetProperty("oldValue").GetRawText());
        Assert.Equal("Login", history[1].GetProperty("oldValue").GetProperty("title").GetString());
        Assert.Equal("Sign in", history[1].GetProperty("newValue").GetProperty("title").GetString());
        Assert.Equal("High", history[1].GetProperty("newValue").GetProperty("priority").GetString());
        Assert.Equal(JsonValueKind.Null, history[2].GetProperty("oldValue").ValueKind);
        Assert.Equal("Login", history[2].GetProperty("newValue").GetProperty("title").GetString());

        var page = await ani.GetAsync($"/tasks/{task}/history?pageSize=1&page=2").Read();
        Assert.Equal(3, page.GetProperty("total").GetInt32());
        Assert.Equal("edited", Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("action").GetString());
    }

    [Fact]
    public async Task Edit_and_move_in_one_call_make_two_rows_and_no_change_makes_none()
    {
        var client = await app.SignIn();
        var project = (await client.PostAsJsonAsync("/projects", new { name = "Shop" }).Read()).Id();
        var parent = (await client.PostAsJsonAsync($"/projects/{project}/tasks", new { title = "Parent" }).Read()).Id();
        var task = (await client.PostAsJsonAsync($"/projects/{project}/tasks", new { title = "Login" }).Read()).Id();

        await client.PatchAsJsonAsync($"/tasks/{task}", new { title = "Sign in", parentId = parent }).Read();
        await client.PatchAsJsonAsync($"/tasks/{task}", new { title = "Sign in", parentId = parent }).Read();
        await client.PatchAsJsonAsync($"/tasks/{task}", new { title = "Rejected", parentId = task });

        Assert.Equal(["created", "edited", "moved"], (await History(client, task)).Select(h => h.GetProperty("action").GetString()).Order());
    }

    [Fact]
    public async Task Edits_at_once_leave_an_unbroken_chain_of_old_and_new_values()
    {
        var client = await app.SignIn();
        var project = (await client.PostAsJsonAsync("/projects", new { name = "Shop" }).Read()).Id();
        var task = (await client.PostAsJsonAsync($"/projects/{project}/tasks", new { title = "Start" }).Read()).Id();

        await Task.WhenAll(Enumerable.Range(0, 20).Select(i => client.PatchAsJsonAsync($"/tasks/{task}", new { title = $"Title {i}" }).Read()));

        var history = await History(client, task);
        Assert.Equal(21, history.Count);
        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(history[i + 1].GetProperty("newValue").GetProperty("title").GetString(), history[i].GetProperty("oldValue").GetProperty("title").GetString());
        }
    }

    [Fact]
    public async Task Changes_to_a_project_are_recorded_and_two_deletes_at_once_count_once()
    {
        var userId = Guid.NewGuid();
        var client = await app.SignIn("Ani", userId);
        var project = (await client.PostAsJsonAsync("/projects", new { name = "Shop" }).Read()).Id();
        await client.PatchAsJsonAsync($"/projects/{project}", new { estimateOn = true }).Read();

        var deletes = await Task.WhenAll(client.DeleteAsync($"/projects/{project}"), client.DeleteAsync($"/projects/{project}"));

        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.NotFound], deletes.Select(d => d.StatusCode).Order());
        await app.Query(async db =>
        {
            var rows = await db.History.Where(h => h.ItemId == project).OrderBy(h => h.Time).ToListAsync();
            Assert.Equal(["created", "edited", "deleted"], rows.Select(h => h.Action));
            Assert.All(rows, h => Assert.Equal(("project", userId), (h.ItemType, h.UserId)));
            Assert.Equal("""{"estimateOn": false}""", rows[1].OldValue!.Value.GetRawText());
        });
    }

    [Fact]
    public async Task History_of_a_hidden_or_unknown_task_is_not_found()
    {
        var client = await app.SignIn();
        var project = (await client.PostAsJsonAsync("/projects", new { name = "Shop" }).Read()).Id();
        var task = (await client.PostAsJsonAsync($"/projects/{project}/tasks", new { title = "Login" }).Read()).Id();
        await client.DeleteAsync($"/projects/{project}");

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/tasks/{task}/history")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/tasks/{Guid.NewGuid()}/history")).StatusCode);
    }
}
