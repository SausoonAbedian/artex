using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Anthropic.Exceptions;
using Artex.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace Artex.Api.Tests;

[Collection("database")]
public class RedoTests(ArtexApp app) : JobTestBase(app)
{
    static readonly byte[] TwoLines = DocumentTextTests.Docx("<w:p><w:r><w:t>Shop</w:t></w:r></w:p><w:p><w:r><w:t>Pay by card</w:t></w:r></w:p>");

    // "Pay" with "Test" under it. "Ship" waits for "Test", and "Test" waits for "Sign".
    const string First = """
        {"number":1,"parent":null,"title":"Shop","description":"","line":1,"blockedBy":[],"relatedTo":[]},
        {"number":2,"parent":1,"title":"Pay","description":"By card","line":2,"blockedBy":[3],"relatedTo":[],"estimateHours":8},
        {"number":3,"parent":2,"title":"Test","description":"","line":2,"blockedBy":[5],"relatedTo":[]},
        {"number":4,"parent":1,"title":"Ship","description":"","line":2,"blockedBy":[3],"relatedTo":[]},
        {"number":5,"parent":1,"title":"Sign","description":"","line":2,"blockedBy":[],"relatedTo":[]}
        """;

    const string Second = """
        {"number":7,"parent":null,"title":"Pay by card","description":"New","line":1,"blockedBy":[8],"relatedTo":[],"estimateHours":2},
        {"number":8,"parent":7,"title":"Form","description":"","line":2,"blockedBy":[],"relatedTo":[]},
        {"number":9,"parent":7,"title":"Refund","description":"","line":2,"blockedBy":[8],"relatedTo":[]}
        """;

    static bool Has(string message, string property) => JsonElement.Parse(message).TryGetProperty(property, out _);
    List<string> Redos => [.. App.Ai.Calls.Select(c => c.Message).Where(m => Has(m, "note"))];
    List<string> Checks => [.. App.Ai.Calls.Select(c => c.Message).Where(m => Has(m, "drafts"))];

    void Answer(Func<string> redo, Func<string>? matches = null) => App.Ai.Answer = (options, _) =>
    {
        var message = App.Ai.Calls[^1].Message;
        return Task.FromResult(FakeAi.Text(options.ModelId == FakeAi.Haiku ? """{"hasRequirements":true}"""
            : Has(message, "drafts") ? $$"""{"matches":[{{matches?.Invoke()}}]}"""
            : $$"""{"tasks":[{{(Has(message, "note") ? redo() : First)}}]}"""));
    };

    async Task<(HttpClient Client, Guid Project, Guid Batch, Dictionary<string, JsonElement> Drafts)> Start(Guid? userId = null, bool withTask = false)
    {
        var client = await App.SignIn("Ani", userId);
        var (project, job) = await Upload(client, TwoLines, """{"name":"Shop","estimateOn":true}""");
        if (withTask) await client.PostAsJsonAsync($"/projects/{project}/tasks", new { title = "Card" }).Read();
        await RunAll();
        var batch = (await client.GetAsync($"/jobs/{job}").Read()).GetProperty("draftBatchId").GetGuid();
        return (client, project, batch, await Read(client, batch));
    }

    static async Task<Dictionary<string, JsonElement>> Read(HttpClient client, Guid batch) =>
        (await client.GetAsync($"/batches/{batch}").Read()).GetProperty("drafts").GetProperty("items").EnumerateArray().ToDictionary(d => d.GetProperty("title").GetString()!);

    static Task<HttpResponseMessage> Redo(HttpClient client, JsonElement draft, string note = "split this smaller") => client.PostAsJsonAsync($"/drafts/{draft.Id()}/redo", new { note });

    static Guid? Parent(JsonElement draft) => draft.GetProperty("parentId") is { ValueKind: JsonValueKind.String } id ? id.GetGuid() : null;

    static string[] Links(JsonElement draft) =>
        [.. draft.GetProperty("links").EnumerateArray().Select(l => $"{l.GetProperty("type").GetString()} {l.GetProperty("draft").GetProperty("title").GetString()}").Order()];

    [Fact]
    public async Task Part_is_replaced_and_the_rest_of_the_tree_stays()
    {
        Answer(() => Second);
        var userId = Guid.NewGuid();
        var (client, _, batch, before) = await Start(userId);

        var response = await Redo(client, before["Pay"]);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var job = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(("Waiting", before["Pay"].Id(), batch), (job.GetProperty("status").GetString(), job.GetProperty("draftId").GetGuid(), job.GetProperty("draftBatchId").GetGuid()));
        Assert.Equal(before.Keys, (await Read(client, batch)).Keys);

        await RunAll();

        Assert.Equal(("Done", null, 1), await State(client, job.Id()));
        // Only the part goes to the AI, with the document and the note.
        Assert.Equal("""
            {"document":"1: Shop\n2: Pay by card\n","part":[{"number":1,"parent":null,"title":"Pay","description":"By card","line":2,"blockedBy":[2],"relatedTo":[],"estimateHours":8,"deadline":null,"priority":null,"difficulty":null},{"number":2,"parent":1,"title":"Test","description":"","line":2,"blockedBy":[],"relatedTo":[],"estimateHours":null,"deadline":null,"priority":null,"difficulty":null}],"note":"split this smaller"}
            """, Assert.Single(Redos));

        var after = await Read(client, batch);
        Assert.Equal(["Form", "Pay by card", "Refund", "Ship", "Shop", "Sign"], after.Keys.Order());
        var pay = after["Pay by card"];
        Assert.Equal((before["Pay"].Id(), before["Shop"].Id(), "New", 2m), (pay.Id(), Parent(pay), pay.GetProperty("description").GetString(), pay.GetProperty("estimateHours").GetDecimal()));
        Assert.Equal((pay.Id(), pay.Id()), (Parent(after["Form"]), Parent(after["Refund"])));
        // "Ship" waited for "Test", and "Test" for "Sign". "Test" is gone, so the part takes its place.
        Assert.Equal(["BlockedBy Form", "BlockedBy Sign", "Blocks Ship"], Links(pay));
        Assert.Equal(["BlockedBy Form"], Links(after["Refund"]));

        await App.Query(async db =>
        {
            var note = await db.History.SingleAsync(h => h.ItemId == job.Id());
            Assert.Equal(("created", userId, "split this smaller"), (note.Action, note.UserId, note.NewValue.GetProperty("note").GetString()));
            Assert.Equal("Pay", (await db.History.SingleAsync(h => h.ItemId == pay.Id())).OldValue!.Value.GetProperty("title").GetString());
            Assert.Equal("deleted", (await db.History.SingleAsync(h => h.ItemId == before["Test"].Id())).Action);
        });
    }

    [Fact]
    public async Task Redone_part_is_compared_again_and_other_choices_stay()
    {
        static string Match(int draft) => $$"""{"draft":{{draft}},"task":1,"certainty":"SameTask","reason":"Same"}""";
        Answer(() => Second, () => string.Join(',', Enumerable.Range(1, 5).Select(Match)));
        var (client, _, batch, before) = await Start(withTask: true);
        foreach (var title in new[] { "Pay", "Ship" }) await client.PatchAsJsonAsync($"/drafts/{before[title].Id()}", new { duplicateChoice = "KeepBoth" }).Read();

        await Redo(client, before["Pay"]).Read();
        await RunAll();

        Assert.True((await client.GetAsync($"/batches/{batch}").Read()).GetProperty("duplicatesChecked").GetBoolean());
        static string? Choice(JsonElement draft) => draft.GetProperty("looksLike").GetProperty("choice").GetString();
        var after = await Read(client, batch);
        // The text of "Pay" is new, so the old choice says nothing about it.
        Assert.Equal((null, "KeepBoth"), (Choice(after["Pay by card"]), Choice(after["Ship"])));
        Assert.Equal((1, 2), (Redos.Count, Checks.Count));
    }

    [Fact]
    public async Task Failed_check_after_a_redo_does_not_pay_for_the_redo_again()
    {
        var failures = 0;
        Answer(() => Second, () => failures-- > 0 ? throw new AnthropicIOException("secret", new()) : "");
        var (client, _, _, before) = await Start(withTask: true);
        failures = 3;

        var job = (await Redo(client, before["Pay"]).Read()).Id();
        await RunAll();
        Assert.Equal("Failed", (await State(client, job)).Status);
        await client.PostAsync($"/jobs/{job}/retry", null).Read();
        await RunAll();

        Assert.Equal(("Done", null, 1), await State(client, job));
        Assert.Equal((1, 5), (Redos.Count, Checks.Count));
    }

    [Fact]
    public async Task One_job_at_a_time_works_on_a_batch()
    {
        Answer(() => throw new AnthropicIOException("secret", new()));
        var (client, _, _, before) = await Start();
        var failed = (await Redo(client, before["Pay"]).Read()).Id();
        await RunAll();
        Answer(() => Second);

        var clicks = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => Redo(client, before[i % 2 == 0 ? "Pay" : "Ship"])));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict, HttpStatusCode.Conflict, HttpStatusCode.Conflict], clicks.Select(c => c.StatusCode).Order());
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/jobs/{failed}/retry", null)).StatusCode);
        await RunAll();
        Assert.Equal(3 + 1, Redos.Count);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/jobs/{failed}/retry", null)).StatusCode);
    }

    public static TheoryData<string, string> BadAnswers => new()
    {
        { "", "must have 1 to 300 tasks" },
        { """{"number":1,"parent":null,"title":"a","description":"","line":1,"blockedBy":[],"relatedTo":[]},{"number":2,"parent":null,"title":"b","description":"","line":1,"blockedBy":[],"relatedTo":[]}""", "one top task" },
        { """{"number":1,"parent":null,"title":"a","description":"","line":3,"blockedBy":[],"relatedTo":[]}""", "not in the document" },
        { """{"number":1,"parent":null,"title":" ","description":"","line":1,"blockedBy":[],"relatedTo":[]}""", "a field is" },
    };

    [Theory]
    [MemberData(nameof(BadAnswers), DisableDiscoveryEnumeration = true)]
    public async Task Bad_answer_changes_nothing(string tasks, string reason)
    {
        Answer(() => tasks);
        var (client, _, batch, before) = await Start();
        var job = (await Redo(client, before["Pay"]).Read()).Id();

        await RunAll();

        var (status, error, tries) = await State(client, job);
        Assert.Equal(("Failed", 3), (status, tries));
        Assert.Contains(reason, error);
        Assert.Equal(before.Values.Select(d => d.ToString()), (await Read(client, batch)).Values.Select(d => d.ToString()));
    }

    [Fact]
    public async Task What_a_person_does_meanwhile_is_not_lost()
    {
        Answer(() => Second);
        var (client, _, batch, before) = await Start();
        await client.PostAsJsonAsync($"/batches/{batch}/drafts", new { title = "Audit", parentId = before["Test"].Id() }).Read();
        before = await Read(client, batch);
        Answer(() =>
        {
            Task.Run(async () =>
            {
                await client.PostAsJsonAsync($"/batches/{batch}/drafts", new { title = "Mine", parentId = before["Test"].Id() }).Read();
                await client.PatchAsJsonAsync($"/drafts/{before["Audit"].Id()}", new { parentId = before["Shop"].Id() }).Read();
            }).Wait();
            return Second;
        });

        await Redo(client, before["Pay"]).Read();
        await RunAll();

        var after = await Read(client, batch);
        Assert.Equal((before["Pay"].Id(), before["Shop"].Id()), (Parent(after["Mine"]), Parent(after["Audit"])));
        Assert.DoesNotContain("Test", after.Keys);
    }

    [Fact]
    public async Task Removed_draft_is_not_redone()
    {
        Answer(() => Second);
        var (client, _, _, before) = await Start();
        var job = (await Redo(client, before["Pay"]).Read()).Id();
        await client.DeleteAsync($"/drafts/{before["Pay"].Id()}");

        await RunAll();

        Assert.Equal(("Failed", "The draft to redo was removed.", 1), await State(client, job));
        Assert.Empty(Redos);
    }

    [Fact]
    public async Task Worker_that_lost_its_job_changes_nothing_and_pays_no_more()
    {
        Answer(() => Second);
        var (client, _, batch, before) = await Start(withTask: true);
        Answer(() =>
        {
            App.Query(db => db.AiJobs.Where(j => j.DraftId != null).ExecuteUpdateAsync(s => s.SetProperty(j => j.Status, JobStatus.Failed))).Wait();
            return Second;
        });
        await Redo(client, before["Pay"]).Read();

        await RunAll();

        Assert.Equal(before.Keys, (await Read(client, batch)).Keys);
        Assert.Equal((1, 1), (Redos.Count, Checks.Count));
    }

    [Fact]
    public async Task Part_that_is_too_large_is_not_sent()
    {
        Answer(() => Second);
        var (client, _, batch, before) = await Start();
        for (var i = 0; i < 21; i++) await client.PostAsJsonAsync($"/batches/{batch}/drafts", new { title = "Long", description = new string('a', 20_000), parentId = before["Pay"].Id() }).Read();
        var job = (await Redo(client, before["Pay"]).Read()).Id();

        await RunAll();

        var (status, error, tries) = await State(client, job);
        Assert.Equal(("Failed", 1), (status, tries));
        Assert.Contains("too large", error);
        Assert.Empty(Redos);
    }

    [Fact]
    public async Task Redo_needs_a_login_a_draft_and_a_note()
    {
        Answer(() => Second);
        var (client, project, _, before) = await Start();

        foreach (var note in new[] { "", " ", "a\0", new string('a', 2_001) }) Assert.Equal(HttpStatusCode.BadRequest, (await Redo(client, before["Pay"], note)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync($"/drafts/{Guid.NewGuid()}/redo", new { note = "a" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Redo(App.CreateClient(), before["Pay"])).StatusCode);
        await client.DeleteAsync($"/projects/{project}");
        Assert.Equal(HttpStatusCode.NotFound, (await Redo(client, before["Pay"])).StatusCode);
    }

    [Fact]
    public void Link_that_would_close_a_circle_becomes_a_loose_one()
    {
        var (a, b, c) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        var added = Drafting.Fit([(a, b, LinkType.BlockedBy)], [(b, c, LinkType.BlockedBy), (c, a, LinkType.BlockedBy), (a, c, LinkType.RelatedTo), (a, b, LinkType.BlockedBy), (a, a, LinkType.BlockedBy)]);

        Assert.Equal([(b, c, LinkType.BlockedBy), (c, a, LinkType.RelatedTo)], added);
    }
}
