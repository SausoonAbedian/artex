using System.Net.Http.Json;
using System.Text.Json;
using Anthropic.Exceptions;
using Artex.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace Artex.Api.Tests;

[Collection("database")]
public class DuplicateTests(ArtexApp app) : JobTestBase(app)
{
    static readonly byte[] TwoLines = DocumentTextTests.Docx("<w:p><w:r><w:t>Shop</w:t></w:r></w:p><w:p><w:r><w:t>Pay by card</w:t></w:r></w:p>");

    static bool IsCheck(ChatOptions options) => ((ChatResponseFormatJson)options.ResponseFormat!).Schema!.Value.GetProperty("properties").TryGetProperty("matches", out _);

    List<string> Checks => [.. App.Ai.Calls.Where(c => IsCheck(c.Options)).Select(c => c.Message)];
    int Draftings => App.Ai.Calls.Count(c => c.Options.ModelId == FakeAi.Sonnet && !IsCheck(c.Options));

    // Two drafts, "Shop" with "Pay by card" under it, and this answer of the duplicate check.
    void Answer(Func<string> matches) => App.Ai.Answer = (options, _) => Task.FromResult(FakeAi.Text(
        options.ModelId == FakeAi.Haiku ? """{"hasRequirements":true}"""
        : IsCheck(options) ? $$"""{"matches":[{{matches()}}]}"""
        : """
          {"tasks":[{"number":1,"parent":null,"title":"Shop","description":"","line":1,"blockedBy":[],"relatedTo":[]},
          {"number":2,"parent":1,"title":"Pay by card","description":"","line":2,"blockedBy":[],"relatedTo":[]}]}
          """));

    static string Match(int draft, int task, string certainty = "SameTask", string reason = "Both are card payment") =>
        JsonSerializer.Serialize(new { draft, task, certainty, reason });

    // A project with the tasks "Payment" and "Card" under it, and an upload that waits for the worker.
    async Task<(HttpClient Client, Guid Project, Guid Job, Guid Card)> Start()
    {
        var client = await App.SignIn();
        var (project, job) = await Upload(client, TwoLines);
        var payment = (await client.PostAsJsonAsync($"/projects/{project}/tasks", new { title = "Payment" }).Read()).Id();
        var card = (await client.PostAsJsonAsync($"/projects/{project}/tasks", new { title = "Card", parentId = payment }).Read()).Id();
        return (client, project, job, card);
    }

    async Task<(bool Checked, Dictionary<string, DraftTask> Drafts)> Saved(Guid project)
    {
        DraftBatch batch = null!;
        await App.Query(async db => batch = await db.DraftBatches.Include(b => b.Tasks).SingleAsync(b => b.ProjectId == project));
        return (batch.DuplicatesChecked, batch.Tasks.ToDictionary(t => t.Title));
    }

    [Fact]
    public async Task Draft_that_looks_like_a_task_is_marked_and_no_task_changes()
    {
        // Named twice: the surest match counts.
        Answer(() => Match(2, 1, "MaybeRelated") + "," + Match(2, 2));
        var (client, project, job, card) = await Start();
        // A task of another project is never sent.
        await client.PostAsJsonAsync($"/projects/{await DocumentTests.NewProject(client)}/tasks", new { title = "Elsewhere" }).Read();

        await Worker.RunNext(default);

        Assert.Equal(("Done", null, 1), await State(client, job));
        var (isChecked, drafts) = await Saved(project);
        Assert.True(isChecked);
        var pay = drafts["Pay by card"];
        Assert.Equal((card, MatchCertainty.SameTask, "Both are card payment"), (pay.LooksLikeTaskId, pay.MatchCertainty, pay.MatchReason));
        Assert.Equal((null, null, null), (drafts["Shop"].LooksLikeTaskId, drafts["Shop"].MatchCertainty, drafts["Shop"].MatchReason));
        Assert.Equal(2, (await client.GetAsync($"/projects/{project}/tasks").Read()).GetProperty("total").GetInt32());
        Assert.Equal("""
            {"drafts":[{"number":1,"parent":null,"title":"Shop"},{"number":2,"parent":1,"title":"Pay by card"}],"tasks":[{"number":1,"parent":null,"title":"Payment"},{"number":2,"parent":1,"title":"Card"}]}
            """, Assert.Single(Checks));
    }

    [Fact]
    public async Task Project_without_tasks_costs_no_duplicate_check()
    {
        Answer(() => throw new InvalidOperationException());
        var client = await App.SignIn();
        var (project, job) = await Upload(client, TwoLines);

        await Worker.RunNext(default);

        Assert.Equal(("Done", null, 1), await State(client, job));
        Assert.True((await Saved(project)).Checked);
        Assert.Empty(Checks);
    }

    public static TheoryData<string, string> BadAnswers => new()
    {
        { Match(0, 1), "does not exist" },
        { Match(3, 1), "does not exist" },
        { Match(1, 0), "does not exist" },
        { Match(1, 3), "does not exist" },
        { Match(1, 1, reason: " "), "a field is" },
        { Match(1, 1, reason: "a\0"), "a field is" },
        { Match(1, 1, reason: new('a', 501)), "a field is" },
        { """{"draft":1,"task":1,"certainty":7,"reason":"a"}""", "a field is" },
        { "null", "a field is" },
        { Match(1, 1, "Sure"), "not in the asked form" },
        { """{"draft":1,"task":1,"certainty":"SameTask"}""", "not in the asked form" },
    };

    [Theory]
    [MemberData(nameof(BadAnswers), DisableDiscoveryEnumeration = true)]
    public async Task Bad_answer_marks_nothing_and_keeps_the_drafts(string matches, string reason)
    {
        // A good match beside the bad one is not saved either.
        Answer(() => Match(2, 2) + "," + matches);
        var (client, project, job, _) = await Start();

        await RunAll();

        var (status, error, tries) = await State(client, job);
        Assert.Equal(("Failed", 3), (status, tries));
        Assert.Contains(reason, error);
        var (isChecked, drafts) = await Saved(project);
        Assert.False(isChecked);
        Assert.All(drafts.Values, d => Assert.Null(d.LooksLikeTaskId));
    }

    [Fact]
    public async Task Failed_check_is_tried_again_without_paying_for_the_drafts_again()
    {
        var failures = 4;
        Answer(() => failures-- > 0 ? throw new AnthropicIOException("secret", new()) : Match(2, 2));
        var (client, project, job, card) = await Start();

        await RunAll();
        Assert.Equal(("Failed", "The AI service could not be reached or refused the call.", 3), await State(client, job));
        await client.PostAsync($"/jobs/{job}/retry", null).Read();
        await RunAll();

        Assert.Equal(("Done", null, 2), await State(client, job));
        Assert.Equal(card, (await Saved(project)).Drafts["Pay by card"].LooksLikeTaskId);
        Assert.Equal((1, 5), (Draftings, Checks.Count));
    }

    [Fact]
    public async Task Worker_that_lost_its_job_marks_nothing()
    {
        var (client, project, job, _) = await Start();
        Answer(() =>
        {
            App.Query(db => db.AiJobs.Where(j => j.Id == job).ExecuteUpdateAsync(s => s.SetProperty(j => j.Status, JobStatus.Failed))).Wait();
            return Match(2, 2);
        });

        await Worker.RunNext(default);

        var (isChecked, drafts) = await Saved(project);
        Assert.False(isChecked);
        Assert.Null(drafts["Pay by card"].LooksLikeTaskId);
    }

    [Fact]
    public async Task Draft_that_a_person_removes_during_the_check_does_not_stop_the_job()
    {
        var (client, project, job, card) = await Start();
        Answer(() =>
        {
            Task.Run(async () => await client.DeleteAsync($"/drafts/{(await Saved(project)).Drafts["Shop"].Id}")).Wait();
            return Match(1, 1) + "," + Match(2, 2);
        });

        await Worker.RunNext(default);

        Assert.Equal(("Done", null, 1), await State(client, job));
        var (isChecked, drafts) = await Saved(project);
        Assert.True(isChecked);
        Assert.Equal(card, Assert.Single(drafts.Values).LooksLikeTaskId);
    }

    [Fact]
    public async Task Too_many_tasks_fail_without_a_call_and_keep_the_drafts()
    {
        Answer(() => Match(2, 2));
        var (client, project, job, _) = await Start();
        await App.Query(async db =>
        {
            var userId = (await db.Projects.SingleAsync(p => p.Id == project)).CreatedById;
            db.AddRange(Enumerable.Range(0, 1_700).Select(_ => new TaskItem { ProjectId = project, Title = new('a', 200), Description = "", CreatedById = userId, CreatedAt = DateTime.UtcNow }));
            await db.SaveChangesAsync();
        });

        await RunAll();

        var (status, error, tries) = await State(client, job);
        Assert.Equal(("Failed", 1), (status, tries));
        Assert.Contains("too many tasks", error);
        Assert.Equal(2, (await Saved(project)).Drafts.Count);
        Assert.Empty(Checks);
    }
}
