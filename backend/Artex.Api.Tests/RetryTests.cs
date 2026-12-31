using System.Net;
using Anthropic.Exceptions;
using Artex.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Artex.Api.Tests;

[Collection("database")]
public class RetryTests(ArtexApp app) : JobTestBase(app)
{
    int Calls(string model) => App.Ai.Calls.Count(c => c.Options.ModelId == model);

    // The drafting call fails this many times and then works.
    void FailDrafting(int times)
    {
        var good = App.Ai.Answer;
        App.Ai.Answer = (options, cancel) => options.ModelId == FakeAi.Sonnet && times-- > 0 ? throw new AnthropicIOException("secret", new()) : good(options, cancel);
    }

    [Fact]
    public async Task Failed_call_is_tried_again_after_a_wait_and_only_that_call()
    {
        FailDrafting(times: 2);
        var client = await App.SignIn();
        var (_, job) = await Upload(client, Scope);

        Assert.True(await Worker.RunNext(default));
        Assert.Equal(("Waiting", null, 1), await State(client, job));
        // Its time has not come yet.
        Assert.False(await Worker.RunNext(default));

        await RunAll();

        Assert.Equal(("Done", null, 3), await State(client, job));
        Assert.Equal((1, 3), (Calls(FakeAi.Haiku), Calls(FakeAi.Sonnet)));
    }

    [Fact]
    public async Task After_three_tries_the_job_stops_until_a_person_tries_again()
    {
        FailDrafting(times: 3);
        var userId = Guid.NewGuid();
        var client = await App.SignIn();
        var (_, job) = await Upload(client, Scope);

        await RunAll();
        await RunAll();

        Assert.Equal(("Failed", "The AI service could not be reached or refused the call.", 3), await State(client, job));
        Assert.Equal(3, Calls(FakeAi.Sonnet));

        var other = await App.SignIn("Bob", userId);
        var clicks = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => other.PostAsync($"/jobs/{job}/retry", null)));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict, HttpStatusCode.Conflict], clicks.Select(c => c.StatusCode).Order());
        Assert.Equal(("Waiting", null, 0), await State(client, job));
        await App.Query(async db => Assert.Equal(userId, (await db.History.SingleAsync(h => h.ItemId == job && h.Action == "retried")).UserId));

        await RunAll();

        Assert.Equal(("Done", null, 1), await State(client, job));
        // The answer of the requirements check was kept.
        Assert.Equal((1, 4), (Calls(FakeAi.Haiku), Calls(FakeAi.Sonnet)));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/jobs/{job}/retry", null)).StatusCode);
    }

    [Fact]
    public async Task Retry_needs_a_login_and_a_job_that_can_be_seen()
    {
        var client = await App.SignIn();
        var (project, job) = await Upload(client, DocumentTextTests.Docx("<w:p/>"));
        await Worker.RunNext(default);
        await client.DeleteAsync($"/projects/{project}");

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/jobs/{job}/retry", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/jobs/{Guid.NewGuid()}/retry", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await App.CreateClient().PostAsync($"/jobs/{job}/retry", null)).StatusCode);
    }
}
