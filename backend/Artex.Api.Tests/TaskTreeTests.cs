using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Artex.Api.Tests;

[Collection("database")]
public class TaskTreeTests(ArtexApp app)
{
    static async Task<Guid> Project(HttpClient client) => (await client.PostAsJsonAsync("/projects", new { name = "Shop" }).Read()).Id();

    static async Task<Guid> Add(HttpClient client, Guid projectId, string title, Guid? parentId = null) =>
        (await client.PostAsJsonAsync($"/projects/{projectId}/tasks", new { title, parentId }).Read()).Id();

    static Task<HttpResponseMessage> Move(HttpClient client, Guid id, Guid? parentId) =>
        client.PatchAsJsonAsync($"/tasks/{id}", new { parentId });

    [Fact]
    public async Task Task_shows_its_parent_and_its_children_in_pages()
    {
        var client = await app.SignIn();
        var project = await Project(client);
        var parent = await Add(client, project, "Login");
        for (var i = 0; i < 3; i++) await Add(client, project, $"Child {i}", parent);

        var first = (await client.GetAsync($"/tasks/{parent}?pageSize=2").Read()).GetProperty("children");
        var second = (await client.GetAsync($"/tasks/{parent}?pageSize=2&page=2").Read()).GetProperty("children");

        Assert.Equal(3, first.GetProperty("total").GetInt32());
        var children = first.GetProperty("items").EnumerateArray().Concat(second.GetProperty("items").EnumerateArray()).ToList();
        Assert.Equal(["Child 0", "Child 1", "Child 2"], children.Select(c => c.GetProperty("title").GetString()).Order());
        Assert.Equal(parent, (await client.GetAsync($"/tasks/{children[0].Id()}").Read()).GetProperty("parentId").GetGuid());
    }

    [Fact]
    public async Task Task_moves_with_its_children_and_back_to_the_top()
    {
        var client = await app.SignIn();
        var project = await Project(client);
        var a = await Add(client, project, "A");
        var b = await Add(client, project, "B");
        var child = await Add(client, project, "Child of A", a);

        await Move(client, a, b).Read();
        Assert.Equal(a, (await client.GetAsync($"/tasks/{b}").Read()).GetProperty("children").GetProperty("items")[0].Id());
        Assert.Equal(a, (await client.GetAsync($"/tasks/{child}").Read()).GetProperty("parentId").GetGuid());

        // An edit without a parent does not move the task.
        Assert.Equal(b, (await client.PatchAsJsonAsync($"/tasks/{a}", new { title = "A2" }).Read()).GetProperty("parentId").GetGuid());
        Assert.Equal(JsonValueKind.Null, (await Move(client, a, null).Read()).GetProperty("parentId").ValueKind);
    }

    [Fact]
    public async Task Task_cannot_go_under_itself_its_descendants_or_another_project()
    {
        var client = await app.SignIn();
        var project = await Project(client);
        var top = await Add(client, project, "Top");
        var middle = await Add(client, project, "Middle", top);
        var bottom = await Add(client, project, "Bottom", middle);
        var elsewhere = await Add(client, await Project(client), "Elsewhere");

        foreach (var parent in new[] { top, middle, bottom, elsewhere, Guid.NewGuid() })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await Move(client, top, parent)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync($"/projects/{project}/tasks", new { title = "New", parentId = elsewhere })).StatusCode);
    }

    [Fact]
    public async Task Two_moves_at_once_never_make_a_loop()
    {
        var client = await app.SignIn();
        var project = await Project(client);
        for (var round = 0; round < 25; round++)
        {
            var a = await Add(client, project, "A");
            var b = await Add(client, project, "B");

            var moves = await Task.WhenAll(Move(client, a, b), Move(client, b, a));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.BadRequest], moves.Select(m => m.StatusCode).Order());
        }
    }

    [Fact]
    public async Task Moves_wait_for_each_other_but_new_tasks_do_not()
    {
        var client = await app.SignIn();
        var project = await Project(client);
        var a = await Add(client, project, "A");
        var b = await Add(client, project, "B");
        await app.Query(async db =>
        {
            // Holds the same lock as a move that is not finished yet.
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"""SELECT 1 FROM "Projects" WHERE "Id" = {project} FOR NO KEY UPDATE""");

            var move = Move(client, a, b);
            await Add(client, project, "C").WaitAsync(TimeSpan.FromSeconds(10));
            await Task.Delay(300);
            Assert.False(move.IsCompleted);

            await transaction.CommitAsync();
            Assert.Equal(HttpStatusCode.OK, (await move).StatusCode);
        });
    }
}
