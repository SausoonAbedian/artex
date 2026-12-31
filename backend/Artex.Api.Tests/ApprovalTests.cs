using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Artex.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Artex.Api.Tests;

[Collection("database")]
public class ApprovalTests(ArtexApp app) : JobTestBase(app)
{
    static DraftTask Draft(string title, int? line, DraftTask? parent = null) => new() { Title = title, Description = "", SourceLine = line, Parent = parent };

    static DraftTask Marked(DraftTask draft, Guid task, DuplicateChoice? choice)
    {
        (draft.LooksLikeTaskId, draft.MatchCertainty, draft.MatchReason, draft.DuplicateChoice) = (task, MatchCertainty.SameTask, "Same", choice);
        return draft;
    }

    static void Link(DraftTask from, DraftTask to, LinkType type = LinkType.BlockedBy) => from.Links.Add(new() { ToDraft = to, Type = type });

    // A project with the tasks "Payment" and "Card", and an uploaded file whose job is done.
    async Task<(HttpClient Client, Guid Project, Guid Payment, Guid Card, Guid Version, Guid Job)> Start(Guid? userId = null)
    {
        var client = await App.SignIn("Ani", userId);
        var (project, job) = await Upload(client, Scope);
        await App.Query(db => db.AiJobs.ExecuteUpdateAsync(s => s.SetProperty(j => j.Status, JobStatus.Failed)));
        async Task<Guid> Task(string title) => (await client.PostAsJsonAsync($"/projects/{project}/tasks", new { title }).Read()).Id();
        var version = (await client.GetAsync($"/jobs/{job}").Read()).GetProperty("documentVersionId").GetGuid();
        return (client, project, await Task("Payment"), await Task("Card"), version, job);
    }

    async Task<Guid> Save(Guid project, Guid version, params DraftTask[] drafts)
    {
        var batch = new DraftBatch { ProjectId = project, DocumentVersionId = version, CreatedAt = DateTime.UtcNow, Tasks = [.. drafts] };
        await App.Query(async db =>
        {
            db.Add(batch);
            await db.SaveChangesAsync();
        });
        return batch.Id;
    }

    static Task<HttpResponseMessage> Approve(HttpClient client, Guid batch) => client.PostAsync($"/batches/{batch}/approve", null);

    static async Task<List<JsonElement>> Tasks(HttpClient client, Guid project) =>
        [.. (await client.GetAsync($"/projects/{project}/tasks?pageSize=100").Read()).GetProperty("items").EnumerateArray()];

    static Guid? Parent(JsonElement task) => task.GetProperty("parentId") is { ValueKind: JsonValueKind.String } id ? id.GetGuid() : null;

    static string[] Items(JsonElement task, string list, Func<JsonElement, string> text) => [.. task.GetProperty(list).GetProperty("items").EnumerateArray().Select(text).Order()];

    [Fact]
    public async Task Drafts_become_tasks_as_the_person_chose()
    {
        var userId = Guid.NewGuid();
        var (client, project, payment, card, version, _) = await Start(userId);
        // "Card" already waits for "Payment".
        await client.PostAsJsonAsync($"/tasks/{card}/links", new { type = "BlockedBy", taskId = payment }).Read();
        var shop = Draft("Shop", 1);
        var pay = Marked(Draft("Pay", 2, shop), payment, DuplicateChoice.UseExistingTask);
        var form = Draft("Form", 3, pay);
        var old = Marked(Draft("Old", 4, shop), card, DuplicateChoice.DropDraft);
        var both = Marked(Draft("Both", 5, old), card, DuplicateChoice.KeepBoth);
        var hand = Draft("Hand", null, old);
        var bank = Marked(Draft("Bank", 6), card, DuplicateChoice.UseExistingTask);
        (form.Description, form.EstimateHours, form.Deadline, form.Priority, form.Difficulty) = ("By card", 2.5m, new(2027, 2, 1), Priority.High, Difficulty.Hard);
        Link(form, pay);
        Link(both, form);
        Link(shop, form, LinkType.RelatedTo);
        // Goes with the dropped draft.
        Link(form, old);
        // Would make "Payment" and "Card" wait for each other.
        Link(pay, bank);
        var batch = await Save(project, version, hand, bank, both, old, form, pay, shop);

        var approved = await Approve(client, batch).Read();

        Assert.Equal(userId, approved.GetProperty("approvedBy").Id());
        Assert.Equal(JsonValueKind.String, approved.GetProperty("approvedAt").ValueKind);
        var tasks = await Tasks(client, project);
        // In the order of the document, after the tasks that were there.
        Assert.Equal(["Payment", "Card", "Shop", "Form", "Both", "Hand"], tasks.Select(t => t.GetProperty("title").GetString()));
        var ids = tasks.ToDictionary(t => t.GetProperty("title").GetString()!, t => t.Id());
        // Under the existing task, and one level up from the dropped draft.
        Assert.Equal([null, null, null, payment, ids["Shop"], ids["Shop"]], tasks.Select(Parent));

        var views = new Dictionary<string, JsonElement>();
        foreach (var (title, id) in ids) views[title] = await client.GetAsync($"/tasks/{id}").Read();
        string[] Links(string title) => Items(views[title], "links", l => $"{l.GetProperty("type").GetString()} {l.GetProperty("task").GetProperty("title").GetString()}");
        Assert.Equal(["Blocks Card", "Blocks Form", "RelatedTo Card"], Links("Payment"));
        Assert.Equal(["BlockedBy Payment", "RelatedTo Both", "RelatedTo Payment"], Links("Card"));
        Assert.Equal(["BlockedBy Payment", "Blocks Both", "RelatedTo Shop"], Links("Form"));
        Assert.Equal(["BlockedBy Form", "RelatedTo Card"], Links("Both"));

        string[] Sources(string title) => Items(views[title], "sources", s => $"{s.GetProperty("documentName").GetString()} {s.GetProperty("version").GetInt32()}:{s.GetProperty("line").GetInt32()}");
        Assert.Equal([["scope 1:2"], ["scope 1:6"], ["scope 1:3"], []], new[] { "Payment", "Card", "Form", "Hand" }.Select(Sources));
        Assert.Equal(("New", "By card", userId), (views["Form"].GetProperty("status").GetString(), views["Form"].GetProperty("description").GetString(), views["Form"].GetProperty("createdBy").Id()));

        await App.Query(async db =>
        {
            // Fields that the project has off are kept, but hidden.
            var saved = await db.Tasks.SingleAsync(t => t.Id == ids["Form"]);
            Assert.Equal((2.5m, new DateOnly(2027, 2, 1), Priority.High, Difficulty.Hard), (saved.EstimateHours, saved.Deadline, saved.Priority, saved.Difficulty));
            var row = await db.History.SingleAsync(h => h.ItemId == batch);
            Assert.Equal(("draft batch", "approved", userId), (row.ItemType, row.Action, row.UserId));
            Assert.Equal(["created", "linked", "linked", "linked", "source added"], await db.History.Where(h => h.ItemId == saved.Id).Select(h => h.Action).Order().ToListAsync());
            // The existing task itself did not change.
            Assert.Equal(["created", "linked", "linked", "linked", "source added"], await db.History.Where(h => h.ItemId == payment).Select(h => h.Action).Order().ToListAsync());
        });
    }

    [Fact]
    public async Task Batch_with_an_open_choice_is_not_approved()
    {
        var (client, project, payment, _, version, _) = await Start();
        var pay = Marked(Draft("Pay", 1), payment, null);
        var batch = await Save(project, version, pay, Draft("Shop", 2));

        var response = await Approve(client, batch);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("need a choice: 1", await response.Content.ReadAsStringAsync());
        Assert.Equal(2, (await Tasks(client, project)).Count);
        // A draft that is removed needs no choice.
        await client.DeleteAsync($"/drafts/{pay.Id}");
        await Approve(client, batch).Read();
        Assert.Equal(3, (await Tasks(client, project)).Count);
    }

    [Fact]
    public async Task Clicks_at_once_approve_once_and_then_nothing_changes()
    {
        var (client, project, _, _, version, job) = await Start();
        var shop = Draft("Shop", 1);
        var batch = await Save(project, version, shop);

        var clicks = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Approve(client, batch)));

        Assert.Equal([HttpStatusCode.OK, .. Enumerable.Repeat(HttpStatusCode.Conflict, 4)], clicks.Select(c => c.StatusCode).Order());
        Assert.Equal(3, (await Tasks(client, project)).Count);
        foreach (var call in new[]
        {
            client.PostAsJsonAsync($"/batches/{batch}/drafts", new { title = "a" }),
            client.PatchAsJsonAsync($"/drafts/{shop.Id}", new { title = "a" }),
            client.DeleteAsync($"/drafts/{shop.Id}"),
            client.PostAsJsonAsync($"/drafts/{shop.Id}/redo", new { note = "a" }),
            client.PostAsync($"/jobs/{job}/retry", null),
        }) Assert.Equal(HttpStatusCode.Conflict, (await call).StatusCode);
        Assert.False(await Worker.RunNext(default));
        Assert.Empty(App.Ai.Calls);
    }

    [Fact]
    public async Task Batch_waits_for_the_AI()
    {
        var (client, project, _, _, version, job) = await Start();
        var batch = await Save(project, version, Draft("Shop", 1));
        await client.PostAsync($"/jobs/{job}/retry", null).Read();

        Assert.Equal(HttpStatusCode.Conflict, (await Approve(client, batch)).StatusCode);

        await RunAll();
        Assert.Equal(HttpStatusCode.OK, (await Approve(client, batch)).StatusCode);
    }

    [Fact]
    public async Task Retry_and_approval_at_once_never_both_happen()
    {
        for (var i = 0; i < 10; i++)
        {
            var (client, project, _, _, version, job) = await Start();
            var batch = await Save(project, version, Draft("Shop", 1));

            var calls = await Task.WhenAll(Approve(client, batch), client.PostAsync($"/jobs/{job}/retry", null));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], calls.Select(c => c.StatusCode).Order());
        }
    }

    [Fact]
    public async Task Approval_that_fails_halfway_leaves_nothing()
    {
        var (client, project, _, _, version, _) = await Start();
        var (shop, pay) = (Draft("Shop", 1), Draft("Pay", 2));
        Link(pay, shop);
        var batch = await Save(project, version, shop, pay);
        await App.Query(db => db.Database.ExecuteSqlRawAsync("""ALTER TABLE "TaskLinks" ADD CONSTRAINT "Broken" CHECK (false) NOT VALID"""));
        try
        {
            Assert.Equal(HttpStatusCode.InternalServerError, (await Approve(client, batch)).StatusCode);
        }
        finally
        {
            await App.Query(db => db.Database.ExecuteSqlRawAsync("""ALTER TABLE "TaskLinks" DROP CONSTRAINT "Broken" """));
        }

        Assert.Equal(2, (await Tasks(client, project)).Count);
        Assert.Equal(JsonValueKind.Null, (await client.GetAsync($"/batches/{batch}").Read()).GetProperty("approvedAt").ValueKind);
        await App.Query(async db => Assert.False(await db.History.AnyAsync(h => h.ItemId == batch) || await db.TaskSources.AnyAsync(s => s.DocumentVersionId == version)));
        await Approve(client, batch).Read();
        Assert.Equal(4, (await Tasks(client, project)).Count);
    }

    [Fact]
    public async Task Approval_needs_a_login_and_a_batch_that_can_be_seen()
    {
        var (client, project, _, _, version, _) = await Start();
        var batch = await Save(project, version, Draft("Shop", 1));

        Assert.Equal(HttpStatusCode.Unauthorized, (await Approve(App.CreateClient(), batch)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Approve(client, Guid.NewGuid())).StatusCode);
        await client.DeleteAsync($"/projects/{project}");
        Assert.Equal(HttpStatusCode.NotFound, (await Approve(client, batch)).StatusCode);
    }
}
