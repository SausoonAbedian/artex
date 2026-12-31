using System.Text.Json;
using System.Text.Json.Nodes;
using Artex.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace Artex.Api.Tests;

[Collection("database")]
public class DraftingTests(ArtexApp app) : JobTestBase(app)
{
    static readonly byte[] TwoLines = DocumentTextTests.Docx("<w:p><w:r><w:t>Shop</w:t></w:r></w:p><w:p><w:r><w:t>Pay by card</w:t></w:r></w:p>");

    void Draft(string tasks, string reason = "stop") => App.Ai.Answer = (options, _) =>
        Task.FromResult(options.ModelId == FakeAi.Haiku ? FakeAi.Text("""{"hasRequirements":true}""") : FakeAi.Text($$"""{"tasks":[{{tasks}}]}""", reason));

    static string Item(int number, string more = "", int? parent = null) =>
        Edit($$"""{"number":{{number}},"parent":{{parent?.ToString() ?? "null"}},"title":"Task {{number}}","description":"","line":1,"blockedBy":[],"relatedTo":[]}""", more);

    // Puts the fields of the second object over those of the first.
    static string Edit(string item, string more)
    {
        var json = JsonNode.Parse(item)!.AsObject();
        foreach (var (name, value) in JsonNode.Parse($"{{{more}}}")!.AsObject()) json[name] = value?.DeepClone();
        return json.ToJsonString();
    }

    [Fact]
    public async Task Good_answer_is_saved_as_one_batch_apart_from_the_tasks()
    {
        Draft(string.Join(',',
            Item(2, """ "title":"Վճարում","description":"By card","line":2,"blockedBy":[3],"relatedTo":[1],"estimateHours":2.5,"deadline":"2027-02-01","priority":"High" """, parent: 1),
            Item(1, """ "relatedTo":[2] """),
            Item(3, parent: 2)));
        var userId = Guid.NewGuid();
        var client = await App.SignIn("Ani", userId);
        var (project, job) = await Upload(client, TwoLines, """{"name":"Shop","estimateOn":true,"deadlineOn":true}""");

        await Worker.RunNext(default);

        Assert.Equal(("Done", null, 1), await State(client, job));
        var batchId = (await client.GetAsync($"/jobs/{job}").Read()).GetProperty("draftBatchId").GetGuid();
        await App.Query(async db =>
        {
            var batch = await db.DraftBatches.Include(b => b.Tasks).ThenInclude(t => t.Links).SingleAsync(b => b.Id == batchId);
            Assert.Equal(project, batch.ProjectId);
            var tasks = batch.Tasks.ToDictionary(t => t.Title);
            var (shop, pay, last) = (tasks["Task 1"], tasks["Վճարում"], tasks["Task 3"]);
            Assert.Equal((null, shop.Id, pay.Id), (shop.ParentId, pay.ParentId, last.ParentId));
            // Priority is off in this project.
            Assert.Equal(("By card", 2, 2.5m, new DateOnly(2027, 2, 1), null), (pay.Description, pay.SourceLine, pay.EstimateHours, pay.Deadline, pay.Priority));
            // Named on both tasks, saved once.
            Assert.Equal([(pay.Id, last.Id, LinkType.BlockedBy), (shop.Id, pay.Id, LinkType.RelatedTo)],
                batch.Tasks.SelectMany(t => t.Links).Select(l => (l.FromDraftId, l.ToDraftId, l.Type)).OrderBy(l => l.Type));
            var history = await db.History.SingleAsync(h => h.ItemId == batchId);
            Assert.Equal(("draft batch", "created", userId), (history.ItemType, history.Action, history.UserId));
        });
        Assert.Equal(0, (await client.GetAsync($"/projects/{project}/tasks").Read()).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task The_strong_model_is_asked_only_for_the_fields_that_are_on()
    {
        var client = await App.SignIn();
        await Upload(client, TwoLines, """{"name":"Shop","priorityOn":true}""");
        await Worker.RunNext(default);

        var (message, options) = App.Ai.Calls[1];
        Assert.Equal("1: Shop\n2: Pay by card\n", JsonElement.Parse(message).GetProperty("document").GetString());
        Assert.Equal(FakeAi.Sonnet, options.ModelId);
        Assert.Null(options.Tools);
        Assert.InRange(options.MaxOutputTokens!.Value, 1, 64_000);
        var item = Assert.IsType<ChatResponseFormatJson>(options.ResponseFormat).Schema!.Value.GetProperty("properties").GetProperty("tasks").GetProperty("items");
        Assert.Equal(["number", "parent", "title", "description", "line", "blockedBy", "relatedTo", "priority"], item.GetProperty("properties").EnumerateObject().Select(p => p.Name));
        Assert.Equal(8, item.GetProperty("required").GetArrayLength());
    }

    static string Many(int count, Func<int, string> item) => string.Join(',', Enumerable.Range(1, count).Select(item));

    public static TheoryData<string, string> BadAnswers => new()
    {
        { "", "must have 1 to 300 tasks" },
        { Many(301, n => Item(n)), "must have 1 to 300 tasks" },
        { "null", "a field is" },
        { Item(1, """ "title":" " """), "a field is" },
        { Item(1, """ "title":"a\u0000" """), "a field is" },
        { Item(1, $""" "title":"{new string('a', 201)}" """), "a field is" },
        { Item(1, $""" "description":"{new string('a', 20_001)}" """), "a field is" },
        { Item(1, """ "estimateHours":-1 """), "a field is" },
        { Item(1, """ "priority":7 """), "a field is" },
        { Item(1, """ "title":null """), "not in the asked form" },
        { Item(1, """ "blockedBy":null """), "not in the asked form" },
        { Item(1, """ "deadline":"soon" """), "not in the asked form" },
        { Item(1, """ "id":"019b7281-6c00-7a51-9c1e-5d0b6f3a2e01" """), "not in the asked form" },
        { Item(1, """ "line":0 """), "a line that is not in the document" },
        { Item(1, """ "line":3 """), "a line that is not in the document" },
        { Item(1) + "," + Item(1), "the same number" },
        { Item(1, parent: 2), "a parent does not exist" },
        { Item(1, parent: 1), "goes in a circle" },
        { Item(1, parent: 2) + "," + Item(2, parent: 1), "goes in a circle" },
        { Many(11, n => Item(n, parent: n == 1 ? null : n - 1)), "deeper than 10 levels" },
        { Item(1, """ "blockedBy":[2] """), "a link goes to" },
        { Item(1, """ "relatedTo":[1] """), "a link goes to" },
        { Item(1, """ "blockedBy":[2] """) + "," + Item(2, """ "blockedBy":[3] """) + "," + Item(3, """ "blockedBy":[1] """), "block each other in a circle" },
        { Many(50, n => Item(n, $""" "blockedBy":[{string.Join(',', Enumerable.Range(1, n - 1))}] """)), "more than 1000 links" },
    };

    [Theory]
    [MemberData(nameof(BadAnswers), DisableDiscoveryEnumeration = true)]
    public async Task Bad_answer_saves_nothing(string tasks, string reason)
    {
        // A good task beside the bad one is not saved either.
        Draft(tasks.Length is > 0 and < 100_000 && !reason.Contains("300") ? tasks + "," + Item(99) : tasks);
        await Fails(reason);
    }

    [Fact]
    public async Task Answer_that_is_cut_off_saves_nothing()
    {
        Draft(Item(1), "length");
        await Fails("cut off");
    }

    async Task Fails(string reason)
    {
        var client = await App.SignIn();
        var (project, job) = await Upload(client, TwoLines, """{"name":"Shop","estimateOn":true,"deadlineOn":true,"priorityOn":true}""");

        await Worker.RunNext(default);

        var (status, error, _) = await State(client, job);
        Assert.Equal("Failed", status);
        Assert.Contains(reason, error);
        await App.Query(async db => Assert.False(await db.DraftBatches.AnyAsync(b => b.ProjectId == project)));
    }

    [Fact]
    public async Task Deepest_and_largest_allowed_tree_is_saved()
    {
        Draft(Many(300, n => Item(n, parent: n % 10 == 1 ? null : n - 1)));
        var client = await App.SignIn();
        var (project, job) = await Upload(client, TwoLines);

        await Worker.RunNext(default);

        Assert.Equal(("Done", null, 1), await State(client, job));
        await App.Query(async db => Assert.Equal(300, await db.DraftTasks.CountAsync(t => t.Batch!.ProjectId == project)));
    }

    [Fact]
    public async Task Answer_of_a_worker_that_lost_its_job_is_not_saved()
    {
        Draft(Item(1));
        var good = App.Ai.Answer;
        var client = await App.SignIn();
        var (project, job) = await Upload(client, TwoLines);
        App.Ai.Answer = async (options, cancel) =>
        {
            await App.Query(db => db.AiJobs.Where(j => j.Id == job).ExecuteUpdateAsync(s => s.SetProperty(j => j.Status, JobStatus.Failed)));
            return await good(options, cancel);
        };

        await Worker.RunNext(default);

        Assert.Equal("Failed", (await State(client, job)).Status);
        await App.Query(async db => Assert.False(await db.DraftBatches.AnyAsync(b => b.ProjectId == project)));
    }

    [Fact]
    public async Task Two_workers_pay_for_each_job_once()
    {
        var client = await App.SignIn();
        for (var i = 0; i < 4; i++) await Upload(client, TwoLines);

        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Worker.RunNext(default)));

        // One check and one drafting for each of the four.
        Assert.Equal([4, 4], App.Ai.Calls.CountBy(c => c.Options.ModelId!).Select(c => c.Value));
    }
}
