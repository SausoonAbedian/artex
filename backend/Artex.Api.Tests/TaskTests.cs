using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Artex.Api.Tests;

[Collection("database")]
public class TaskTests(ArtexApp app)
{
    static readonly object AllOn = new { name = "Shop", estimateOn = true, deadlineOn = true, priorityOn = true, difficultyOn = true };

    [Fact]
    public async Task Task_is_created_read_and_edited()
    {
        var userId = Guid.NewGuid();
        var client = await app.SignIn("Ani", userId);
        var project = await client.PostAsJsonAsync("/projects", AllOn).Read();

        var response = await client.PostAsJsonAsync($"/projects/{project.Id()}/tasks",
            new { title = "Login", assignedToId = userId, estimateHours = 1.5, deadline = "2027-02-28", priority = "High", difficulty = "Hard" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var task = await client.GetAsync(response.Headers.Location).Read();

        Assert.Equal(7, task.Id().Version);
        Assert.Equal(project.Id(), task.GetProperty("projectId").GetGuid());
        Assert.Equal("", task.GetProperty("description").GetString());
        Assert.Equal("Ani", task.GetProperty("assignedTo").GetProperty("name").GetString());
        Assert.Equal(userId, task.GetProperty("createdBy").Id());
        Assert.Equal(1.5m, task.GetProperty("estimateHours").GetDecimal());
        Assert.Equal("2027-02-28", task.GetProperty("deadline").GetString());
        Assert.Equal("High", task.GetProperty("priority").GetString());
        Assert.Equal("Hard", task.GetProperty("difficulty").GetString());

        // Null empties a field; a field that is left out stays.
        task = await client.PatchAsJsonAsync($"/tasks/{task.Id()}", new { description = "With email", assignedToId = (Guid?)null, deadline = (string?)null }).Read();

        Assert.Equal("Login", task.GetProperty("title").GetString());
        Assert.Equal("With email", task.GetProperty("description").GetString());
        Assert.Equal(JsonValueKind.Null, task.GetProperty("assignedTo").ValueKind);
        Assert.Equal(JsonValueKind.Null, task.GetProperty("deadline").ValueKind);
        Assert.Equal(1.5m, task.GetProperty("estimateHours").GetDecimal());
    }

    [Fact]
    public async Task Field_that_is_switched_off_is_hidden_and_kept()
    {
        var client = await app.SignIn();
        var project = await client.PostAsJsonAsync("/projects", AllOn).Read();
        var task = await client.PostAsJsonAsync($"/projects/{project.Id()}/tasks", new { title = "Login", estimateHours = 3 }).Read();

        await client.PatchAsJsonAsync($"/projects/{project.Id()}", new { estimateOn = false }).Read();
        Assert.Equal(JsonValueKind.Null, (await client.GetAsync($"/tasks/{task.Id()}").Read()).GetProperty("estimateHours").ValueKind);
        var edit = await client.PatchAsJsonAsync($"/tasks/{task.Id()}", new { estimateHours = (int?)null });
        Assert.Equal(HttpStatusCode.BadRequest, edit.StatusCode);

        await client.PatchAsJsonAsync($"/projects/{project.Id()}", new { estimateOn = true }).Read();
        Assert.Equal(3, (await client.GetAsync($"/tasks/{task.Id()}").Read()).GetProperty("estimateHours").GetDecimal());
    }

    [Fact]
    public async Task Tasks_of_a_deleted_project_are_hidden()
    {
        var client = await app.SignIn();
        var project = await client.PostAsJsonAsync("/projects", AllOn).Read();
        var task = await client.PostAsJsonAsync($"/projects/{project.Id()}/tasks", new { title = "Login" }).Read();

        await client.DeleteAsync($"/projects/{project.Id()}");

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/tasks/{task.Id()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsJsonAsync($"/tasks/{task.Id()}", new { title = "New" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync($"/projects/{project.Id()}/tasks", new { title = "New" })).StatusCode);
    }

    [Theory]
    [InlineData("""{"title":" "}""")]
    [InlineData("""{"title":"a\u0000b"}""")]
    [InlineData("""{"title":"a","description":"a\u0000b"}""")]
    [InlineData("""{"title":"a","assignedToId":"42"}""")]
    [InlineData("""{"title":"a","assignedToId":"0197f3c2-0000-7000-8000-000000000000"}""")]
    [InlineData("""{"title":"a","estimateHours":-1}""")]
    [InlineData("""{"title":"a","deadline":"tomorrow"}""")]
    [InlineData("""{"title":"a","priority":"Huge"}""")]
    [InlineData("""{"title":"a","priority":99}""")]
    [InlineData("""{"title":"a","difficulty":99}""")]
    public async Task Bad_input_is_rejected_on_create_and_edit(string body)
    {
        var client = await app.SignIn();
        var project = await client.PostAsJsonAsync("/projects", AllOn).Read();
        var task = await client.PostAsJsonAsync($"/projects/{project.Id()}/tasks", new { title = "Login" }).Read();
        StringContent Body() => new(body, Encoding.UTF8, "application/json");

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync($"/projects/{project.Id()}/tasks", Body())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsync($"/tasks/{task.Id()}", Body())).StatusCode);
    }

    [Fact]
    public async Task New_task_needs_a_title()
    {
        var client = await app.SignIn();
        var project = await client.PostAsJsonAsync("/projects", AllOn).Read();

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/projects/{project.Id()}/tasks", new { description = "a" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/projects/{project.Id()}/tasks", new { title = (string?)null })).StatusCode);
    }
}
