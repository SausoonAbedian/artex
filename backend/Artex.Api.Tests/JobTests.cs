using System.Net;
using System.Text;
using Artex.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Artex.Api.Tests;

// A worker and a fake AI, with no jobs left from other tests.
public abstract class JobTestBase(ArtexApp app) : IAsyncLifetime
{
    protected static readonly byte[] Scope = DocumentTextTests.Docx("<w:p><w:r><w:t>secret</w:t></w:r></w:p>");

    protected ArtexApp App => app;
    protected JobWorker Worker => app.Services.GetRequiredService<JobWorker>();

    public Task InitializeAsync()
    {
        app.Ai.Reset();
        return app.Query(db => db.AiJobs.IgnoreQueryFilters().ExecuteDeleteAsync());
    }

    public Task DisposeAsync() => Task.CompletedTask;

    protected static async Task<(Guid Project, Guid Job)> Upload(HttpClient client, byte[] file, string newProject = """{"name":"Shop"}""")
    {
        var project = (await client.PostAsync("/projects", new StringContent(newProject, Encoding.UTF8, "application/json")).Read()).Id();
        var document = await DocumentTests.Upload(client, $"/projects/{project}/documents", "scope.docx", file).Read();
        return (project, document.GetProperty("versions")[0].GetProperty("jobId").GetGuid());
    }

    // Runs everything, without the wait between two tries.
    protected async Task RunAll()
    {
        do await app.Query(db => db.AiJobs.IgnoreQueryFilters().ExecuteUpdateAsync(s => s.SetProperty(j => j.NextTryAt, (DateTime?)null)));
        while (await Worker.RunNext(default));
    }

    protected static async Task<(string? Status, string? Error, int Tries)> State(HttpClient client, Guid job)
    {
        var view = await client.GetAsync($"/jobs/{job}").Read();
        return (view.GetProperty("status").GetString(), view.GetProperty("error").GetString(), view.GetProperty("tries").GetInt32());
    }
}

[Collection("database")]
public class JobTests(ArtexApp app) : JobTestBase(app)
{
    [Fact]
    public async Task Upload_queues_a_job_and_the_worker_does_it_once()
    {
        var client = await App.SignIn();
        var (_, job) = await Upload(client, Scope);
        Assert.Equal(("Waiting", null, 0), await State(client, job));

        Assert.True(await Worker.RunNext(default));

        Assert.Equal(("Done", null, 1), await State(client, job));
        Assert.False(await Worker.RunNext(default));
    }

    [Fact]
    public async Task New_version_gets_its_own_job()
    {
        var client = await App.SignIn();
        var document = (await DocumentTests.Upload(client, $"/projects/{await DocumentTests.NewProject(client)}/documents", "scope.docx", Scope).Read()).Id();

        var versions = (await DocumentTests.Upload(client, $"/documents/{document}/versions", "scope.docx", Scope).Read()).GetProperty("versions");

        Assert.Equal(2, versions.EnumerateArray().Select(v => v.GetProperty("jobId").GetGuid()).Distinct().Count());
    }

    [Fact]
    public async Task File_that_cannot_be_read_fails_with_the_reason()
    {
        var client = await App.SignIn();
        var (_, job) = await Upload(client, DocumentTextTests.Docx("<w:p/>"));

        await Worker.RunNext(default);

        Assert.Equal(("Failed", "The file has no text. It may be a scan.", 1), await State(client, job));
    }

    [Fact]
    public async Task Workers_at_the_same_moment_never_take_the_same_job()
    {
        var client = await App.SignIn();
        for (var i = 0; i < 5; i++) await Upload(client, Scope);

        var taken = new List<Job?>();
        await Task.WhenAll(Enumerable.Range(0, 9).Select(_ => App.Query(async db =>
        {
            var job = await new JobQueue(db).Take(default);
            lock (taken) taken.Add(job);
        })));

        Assert.Equal(4, taken.Count(j => j is null));
        Assert.Equal(5, taken.OfType<Job>().Select(j => j.Id).Distinct().Count());
    }

    [Fact]
    public async Task Job_whose_worker_is_gone_fails_and_is_not_run_again()
    {
        var client = await App.SignIn();
        var (_, lost) = await Upload(client, Scope);
        var (_, alive) = await Upload(client, Scope);
        await App.Query(async db =>
        {
            var queue = new JobQueue(db);
            var job = (await queue.Take(default))!;
            await queue.Take(default);
            await db.AiJobs.Where(j => j.Id == lost).ExecuteUpdateAsync(s => s.SetProperty(j => j.StartedAt, j => j.StartedAt - JobQueue.LostAfter));

            Assert.Null(await queue.Take(default));
            // The worker was only slow: what it made comes too late.
            Assert.False(await queue.Finish(job, null, default));
        });

        Assert.Equal(("Failed", JobWorker.Interrupted, 1), await State(client, lost));
        Assert.Equal(("Running", null, 1), await State(client, alive));
    }

    [Fact]
    public async Task Job_of_a_deleted_project_is_hidden_and_not_worked_on()
    {
        var client = await App.SignIn();
        var (project, job) = await Upload(client, Scope);
        await client.DeleteAsync($"/projects/{project}");

        await Worker.RunNext(default);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/jobs/{job}")).StatusCode);
        await App.Query(async db => Assert.Equal("The project was deleted.", (await db.AiJobs.IgnoreQueryFilters().SingleAsync(j => j.Id == job)).Error));
    }

    [Fact]
    public async Task Worker_runs_by_itself_and_stops()
    {
        var client = await App.SignIn();
        var (_, job) = await Upload(client, Scope);

        await Worker.StartAsync(default);
        try
        {
            for (var i = 0; i < 100 && (await State(client, job)).Status != "Done"; i++) await Task.Delay(200);
        }
        finally
        {
            await Worker.StopAsync(default);
        }

        Assert.Equal(("Done", null, 1), await State(client, job));
    }

    [Fact]
    public async Task Job_needs_a_login() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await App.CreateClient().GetAsync($"/jobs/{Guid.NewGuid()}")).StatusCode);
}
