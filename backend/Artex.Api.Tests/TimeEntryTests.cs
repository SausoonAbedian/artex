using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Artex.Api.Tests;

[Collection("database")]
public class TimeEntryTests(ArtexApp app)
{
    static async Task<Guid> Project(HttpClient client) =>
        (await client.PostAsJsonAsync("/projects", new { name = "Shop", timeSpentOn = true }).Read()).Id();

    static async Task<Guid> AddTask(HttpClient client, Guid projectId, Guid? parentId = null) =>
        (await client.PostAsJsonAsync($"/projects/{projectId}/tasks", new { title = "Login", parentId }).Read()).Id();

    static Task<JsonElement> Log(HttpClient client, Guid taskId, decimal hours, string workDate = "2026-12-30") =>
        client.PostAsJsonAsync($"/tasks/{taskId}/time", new { hours, workDate }).Read();

    static Task<JsonElement> List(HttpClient client, Guid taskId, string query = "") => client.GetAsync($"/tasks/{taskId}/time{query}").Read();

    [Fact]
    public async Task Time_is_logged_on_a_parent_corrected_by_someone_else_and_removed()
    {
        var (aniId, davitId) = (Guid.NewGuid(), Guid.NewGuid());
        var ani = await app.SignIn("Ani", aniId);
        var davit = await app.SignIn("Davit", davitId);
        var project = await Project(ani);
        var task = await AddTask(ani, project);
        await AddTask(ani, project, task);

        var response = await ani.PostAsJsonAsync($"/tasks/{task}/time", new { hours = 1.25, workDate = "2026-12-30" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var entry = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((7, task, aniId), (entry.Id().Version, entry.GetProperty("taskId").GetGuid(), entry.GetProperty("user").Id()));
        Assert.Equal("2026-12-30", entry.GetProperty("workDate").GetString());

        // A field that is left out stays, and so does the person who logged it.
        entry = await davit.PatchAsJsonAsync($"/time/{entry.Id()}", new { hours = 2.5 }).Read();
        Assert.Equal((2.5m, "2026-12-30", aniId),
            (entry.GetProperty("hours").GetDecimal(), entry.GetProperty("workDate").GetString(), entry.GetProperty("user").Id()));

        Assert.Equal(HttpStatusCode.NoContent, (await davit.DeleteAsync($"/time/{entry.Id()}")).StatusCode);
        Assert.Equal(0, (await List(ani, task)).GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await ani.PatchAsJsonAsync($"/time/{entry.Id()}", new { hours = 1 })).StatusCode);

        await app.Query(async db =>
        {
            var rows = await db.History.Where(h => h.ItemId == entry.Id()).OrderBy(h => h.Time).ToListAsync();
            Assert.Equal([("time entry", "created", aniId), ("time entry", "edited", davitId), ("time entry", "deleted", davitId)],
                rows.Select(h => (h.ItemType, h.Action, h.UserId)));
            Assert.Equal((1.25m, 2.5m), (rows[1].OldValue!.Value.GetProperty("hours").GetDecimal(), rows[1].NewValue.GetProperty("hours").GetDecimal()));
        });
    }

    [Fact]
    public async Task Entries_come_in_pages_with_the_latest_work_date_first()
    {
        var client = await app.SignIn();
        var task = await AddTask(client, await Project(client));
        foreach (var day in new[] { "2026-12-02", "2026-12-03", "2026-12-01" }) await Log(client, task, 1, day);

        var first = await List(client, task, "?pageSize=2");
        var second = await List(client, task, "?pageSize=2&page=2");

        Assert.Equal(3, first.GetProperty("total").GetInt32());
        Assert.Equal(["2026-12-03", "2026-12-02", "2026-12-01"],
            first.GetProperty("items").EnumerateArray().Concat(second.GetProperty("items").EnumerateArray()).Select(e => e.GetProperty("workDate").GetString()));
    }

    [Fact]
    public async Task Total_hours_add_up_the_whole_tree_and_follow_every_change()
    {
        var client = await app.SignIn();
        var project = await Project(client);
        var top = await AddTask(client, project);
        var child = await AddTask(client, project, top);
        var grandchild = await AddTask(client, project, child);
        var other = await AddTask(client, project);
        async Task<decimal[]> Totals()
        {
            var totals = new List<decimal>();
            foreach (var id in new[] { top, child, grandchild, other })
            {
                totals.Add((await client.GetAsync($"/tasks/{id}").Read()).GetProperty("totalHours").GetDecimal());
            }
            return [.. totals];
        }
        Assert.Equal([0, 0, 0, 0], await Totals());

        await Log(client, top, 1);
        await Log(client, child, 2);
        await Log(client, child, 0.25m);
        var entry = (await Log(client, grandchild, 4)).Id();
        Assert.Equal([7.25m, 6.25m, 4, 0], await Totals());

        await client.PatchAsJsonAsync($"/time/{entry}", new { hours = 5 }).Read();
        Assert.Equal([8.25m, 7.25m, 5, 0], await Totals());

        await client.PatchAsJsonAsync($"/tasks/{grandchild}", new { parentId = other }).Read();
        Assert.Equal([3.25m, 2.25m, 5, 5], await Totals());

        await client.DeleteAsync($"/time/{entry}");
        Assert.Equal([3.25m, 2.25m, 0, 0], await Totals());

        await client.PatchAsJsonAsync($"/projects/{project}", new { timeSpentOn = false }).Read();
        Assert.Equal(JsonValueKind.Null, (await client.GetAsync($"/tasks/{top}").Read()).GetProperty("totalHours").ValueKind);
    }

    [Fact]
    public async Task Time_that_is_switched_off_is_hidden_and_kept()
    {
        var client = await app.SignIn();
        var project = await Project(client);
        var task = await AddTask(client, project);
        var entry = (await Log(client, task, 3)).Id();

        await client.PatchAsJsonAsync($"/projects/{project}", new { timeSpentOn = false }).Read();
        Assert.Equal(0, (await List(client, task)).GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/tasks/{task}/time", new { hours = 1, workDate = "2026-12-30" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsJsonAsync($"/time/{entry}", new { hours = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.DeleteAsync($"/time/{entry}")).StatusCode);

        await client.PatchAsJsonAsync($"/projects/{project}", new { timeSpentOn = true }).Read();
        Assert.Equal(3, Assert.Single((await List(client, task)).GetProperty("items").EnumerateArray()).GetProperty("hours").GetDecimal());
    }

    [Fact]
    public async Task Time_of_a_deleted_project_or_an_unknown_task_is_not_found()
    {
        var client = await app.SignIn();
        var project = await Project(client);
        var task = await AddTask(client, project);
        var entry = (await Log(client, task, 3)).Id();
        await client.DeleteAsync($"/projects/{project}");

        foreach (var id in new[] { task, Guid.NewGuid() })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/tasks/{id}/time")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync($"/tasks/{id}/time", new { hours = 1, workDate = "2026-12-30" })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsJsonAsync($"/time/{entry}", new { hours = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/time/{entry}")).StatusCode);
    }

    [Theory]
    [InlineData("""{"hours":0,"workDate":"2026-12-30"}""")]
    [InlineData("""{"hours":-1,"workDate":"2026-12-30"}""")]
    [InlineData("""{"hours":24.01,"workDate":"2026-12-30"}""")]
    [InlineData("""{"hours":1.005,"workDate":"2026-12-30"}""")]
    [InlineData("""{"hours":1e40,"workDate":"2026-12-30"}""")]
    [InlineData("""{"hours":"much","workDate":"2026-12-30"}""")]
    [InlineData("""{"hours":1,"workDate":"yesterday"}""")]
    [InlineData("""{"hours":1,"workDate":"9999-12-31"}""")]
    [InlineData("""{"hours":1,"workDate":"0001-01-01"}""")]
    public async Task Bad_input_is_rejected_when_logging_and_correcting(string body)
    {
        var client = await app.SignIn();
        var task = await AddTask(client, await Project(client));
        var entry = (await Log(client, task, 3)).Id();
        StringContent Body() => new(body, Encoding.UTF8, "application/json");

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync($"/tasks/{task}/time", Body())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsync($"/time/{entry}", Body())).StatusCode);
    }

    [Theory]
    [InlineData("""{"hours":1}""")]
    [InlineData("""{"workDate":"2026-12-30"}""")]
    [InlineData("""{"hours":null,"workDate":"2026-12-30"}""")]
    public async Task New_entry_needs_hours_and_a_work_date(string body)
    {
        var client = await app.SignIn();
        var task = await AddTask(client, await Project(client));

        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsync($"/tasks/{task}/time", new StringContent(body, Encoding.UTF8, "application/json"))).StatusCode);
    }

    [Fact]
    public async Task Corrections_at_once_leave_an_unbroken_history_and_two_removals_count_once()
    {
        var client = await app.SignIn();
        var entry = (await Log(client, await AddTask(client, await Project(client)), 24)).Id();

        await Task.WhenAll(Enumerable.Range(1, 20).Select(hours => client.PatchAsJsonAsync($"/time/{entry}", new { hours }).Read()));
        var removals = await Task.WhenAll(client.DeleteAsync($"/time/{entry}"), client.DeleteAsync($"/time/{entry}"));

        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.NotFound], removals.Select(r => r.StatusCode).Order());
        await app.Query(async db =>
        {
            var rows = await db.History.Where(h => h.ItemId == entry).OrderBy(h => h.Time).ToListAsync();
            Assert.Equal(22, rows.Count);
            for (var i = 1; i <= 20; i++)
            {
                Assert.Equal(rows[i - 1].NewValue.GetProperty("hours").GetDecimal(), rows[i].OldValue!.Value.GetProperty("hours").GetDecimal());
            }
        });
    }
}
