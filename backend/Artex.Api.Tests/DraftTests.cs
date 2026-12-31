using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Artex.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Artex.Api.Tests;

[Collection("database")]
public class DraftTests(ArtexApp app)
{
    static readonly object AllOn = new { name = "Shop", estimateOn = true, deadlineOn = true, priorityOn = true, difficultyOn = true };

    // A batch as the worker saves it: Shop > Pay > Test, where Pay looks like the task "Payment" and waits for Test.
    async Task<(HttpClient Client, Guid Project, Guid Batch, Dictionary<string, Guid> Ids)> Start(Guid? userId = null)
    {
        var client = await app.SignIn("Ani", userId);
        var project = (await client.PostAsJsonAsync("/projects", AllOn).Read()).Id();
        var task = (await client.PostAsJsonAsync($"/projects/{project}/tasks", new { title = "Payment" }).Read()).Id();
        var version = (await DocumentTests.Upload(client, $"/projects/{project}/documents", "scope.docx", DocumentTextTests.Docx("<w:p/>")).Read()).GetProperty("versions")[0].Id();
        var shop = new DraftTask { Title = "Shop", Description = "", SourceLine = 1 };
        var pay = new DraftTask { Title = "Pay", Description = "By card", SourceLine = 2, Parent = shop, EstimateHours = 3, LooksLikeTaskId = task, MatchCertainty = MatchCertainty.MaybeRelated, MatchReason = "Both pay" };
        var test = new DraftTask { Title = "Test", Description = "", SourceLine = 3, Parent = pay };
        pay.Links.Add(new() { ToDraft = test, Type = LinkType.BlockedBy });
        shop.Links.Add(new() { ToDraft = pay, Type = LinkType.RelatedTo });
        var batch = new DraftBatch { ProjectId = project, DocumentVersionId = version, CreatedAt = DateTime.UtcNow, DuplicatesChecked = true, Tasks = [test, pay, shop] };
        await app.Query(async db =>
        {
            db.Add(batch);
            await db.SaveChangesAsync();
        });
        return (client, project, batch.Id, batch.Tasks.ToDictionary(t => t.Title, t => t.Id));
    }

    static async Task<Dictionary<string, JsonElement>> Read(HttpClient client, Guid batch) =>
        (await client.GetAsync($"/batches/{batch}").Read()).GetProperty("drafts").GetProperty("items").EnumerateArray().ToDictionary(d => d.GetProperty("title").GetString()!);

    static Guid? Parent(JsonElement draft) => draft.GetProperty("parentId").ValueKind == JsonValueKind.Null ? null : draft.GetProperty("parentId").GetGuid();

    [Fact]
    public async Task Batch_is_read_with_its_tree_links_and_marks()
    {
        var (client, project, batch, ids) = await Start();

        var row = Assert.Single((await client.GetAsync($"/projects/{project}/batches").Read()).GetProperty("items").EnumerateArray());
        Assert.Equal((batch, true), (row.Id(), row.GetProperty("duplicatesChecked").GetBoolean()));

        var view = await client.GetAsync($"/batches/{batch}?pageSize=2").Read();
        Assert.Equal((batch, project, 3), (view.Id(), view.GetProperty("projectId").GetGuid(), view.GetProperty("drafts").GetProperty("total").GetInt32()));
        // In the order of the document.
        Assert.Equal(["Shop", "Pay"], view.GetProperty("drafts").GetProperty("items").EnumerateArray().Select(d => d.GetProperty("title").GetString()!));

        var drafts = await Read(client, batch);
        var pay = drafts["Pay"];
        Assert.Equal((null, ids["Shop"], ids["Pay"]), (Parent(drafts["Shop"]), Parent(pay), Parent(drafts["Test"])));
        Assert.Equal(("By card", 2, 3), (pay.GetProperty("description").GetString(), pay.GetProperty("sourceLine").GetInt32(), pay.GetProperty("estimateHours").GetDecimal()));
        var mark = pay.GetProperty("looksLike");
        Assert.Equal(("Payment", "MaybeRelated", "Both pay"), (mark.GetProperty("task").GetProperty("title").GetString(), mark.GetProperty("certainty").GetString(), mark.GetProperty("reason").GetString()));
        Assert.Equal(JsonValueKind.Null, drafts["Shop"].GetProperty("looksLike").ValueKind);
        string[] Links(string title) => [.. drafts[title].GetProperty("links").EnumerateArray().Select(l => $"{l.GetProperty("type").GetString()} {l.GetProperty("draft").GetProperty("title").GetString()}").Order()];
        Assert.Equal(["RelatedTo Pay"], Links("Shop"));
        Assert.Equal(["BlockedBy Test", "RelatedTo Shop"], Links("Pay"));
        Assert.Equal(["Blocks Pay"], Links("Test"));
    }

    [Fact]
    public async Task Draft_is_edited_and_moved_with_history()
    {
        var userId = Guid.NewGuid();
        var (client, _, batch, ids) = await Start(userId);

        // Null empties a field; a field that is left out stays.
        var pay = await client.PatchAsJsonAsync($"/drafts/{ids["Pay"]}", new { title = "Pay by card", estimateHours = (int?)null, deadline = "2027-02-28", parentId = (Guid?)null }).Read();

        Assert.Equal(("Pay by card", "By card", "2027-02-28", null), (pay.GetProperty("title").GetString(), pay.GetProperty("description").GetString(), pay.GetProperty("deadline").GetString(), Parent(pay)));
        Assert.Equal(JsonValueKind.Null, pay.GetProperty("estimateHours").ValueKind);
        Assert.Equal(ids["Pay"], Parent((await Read(client, batch))["Test"]));
        await app.Query(async db =>
        {
            var rows = await db.History.Where(h => h.ItemId == ids["Pay"]).OrderBy(h => h.Action).ToListAsync();
            Assert.Equal([("draft", "edited", userId), ("draft", "moved", userId)], rows.Select(h => (h.ItemType, h.Action, h.UserId)));
            Assert.Equal("Pay", rows[0].OldValue!.Value.GetProperty("title").GetString());
        });
    }

    [Fact]
    public async Task Person_chooses_what_happens_to_a_marked_draft()
    {
        var userId = Guid.NewGuid();
        var (client, project, batch, ids) = await Start(userId);
        static string? Choice(JsonElement draft) => draft.GetProperty("looksLike").GetProperty("choice").GetString();
        Assert.Null(Choice((await Read(client, batch))["Pay"]));

        foreach (var choice in new[] { "UseExistingTask", "KeepBoth", "DropDraft", null })
        {
            Assert.Equal(choice, Choice(await client.PatchAsJsonAsync($"/drafts/{ids["Pay"]}", new { duplicateChoice = choice }).Read()));
        }
        await client.PatchAsJsonAsync($"/drafts/{ids["Pay"]}", new { duplicateChoice = "DropDraft" }).Read();
        // An edit without the choice keeps it, and the draft stays until the batch is approved.
        await client.PatchAsJsonAsync($"/drafts/{ids["Pay"]}", new { title = "Pay" }).Read();
        Assert.Equal("DropDraft", Choice((await Read(client, batch))["Pay"]));
        Assert.Equal(1, (await client.GetAsync($"/projects/{project}/tasks").Read()).GetProperty("total").GetInt32());

        await app.Query(async db =>
        {
            var rows = await db.History.Where(h => h.ItemId == ids["Pay"]).ToListAsync();
            Assert.Equal(5, rows.Count);
            Assert.All(rows, h => Assert.Equal(("draft", "edited", userId), (h.ItemType, h.Action, h.UserId)));
        });
    }

    [Fact]
    public async Task Draft_without_a_mark_has_nothing_to_choose()
    {
        var (client, _, batch, ids) = await Start();

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsJsonAsync($"/drafts/{ids["Shop"]}", new { title = "New", duplicateChoice = "KeepBoth" })).StatusCode);
        // Nothing of the edit is saved.
        Assert.Contains("Shop", (await Read(client, batch)).Keys);
    }

    [Fact]
    public async Task Draft_is_added_by_hand()
    {
        var userId = Guid.NewGuid();
        var (client, project, batch, ids) = await Start(userId);

        var response = await client.PostAsJsonAsync($"/batches/{batch}/drafts", new { title = "Refund", parentId = ids["Pay"], priority = "High" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var refund = (await Read(client, batch))["Refund"];
        Assert.Equal((ids["Pay"], "High", JsonValueKind.Null), (Parent(refund), refund.GetProperty("priority").GetString(), refund.GetProperty("sourceLine").ValueKind));
        await app.Query(async db =>
        {
            var row = await db.History.SingleAsync(h => h.ItemId == refund.Id());
            Assert.Equal(("draft", "created", userId), (row.ItemType, row.Action, row.UserId));
        });
        // Still no real task.
        Assert.Equal(1, (await client.GetAsync($"/projects/{project}/tasks").Read()).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Removed_draft_leaves_its_children_one_level_up()
    {
        var userId = Guid.NewGuid();
        var (client, _, batch, ids) = await Start(userId);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/drafts/{ids["Pay"]}")).StatusCode);

        var drafts = await Read(client, batch);
        Assert.Equal(["Shop", "Test"], drafts.Keys);
        Assert.Equal(ids["Shop"], Parent(drafts["Test"]));
        // Its links go with it.
        Assert.All(drafts.Values, d => Assert.Equal(0, d.GetProperty("links").GetArrayLength()));
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/drafts/{ids["Pay"]}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsJsonAsync($"/drafts/{ids["Pay"]}", new { title = "a" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsJsonAsync($"/drafts/{ids["Test"]}", new { parentId = ids["Pay"] })).StatusCode);
        await app.Query(async db =>
        {
            Assert.Equal("deleted", (await db.History.SingleAsync(h => h.ItemId == ids["Pay"])).Action);
            Assert.Equal("moved", (await db.History.SingleAsync(h => h.ItemId == ids["Test"])).Action);
        });
    }

    [Fact]
    public async Task Draft_goes_only_under_another_draft_of_its_batch()
    {
        var (client, _, batch, ids) = await Start();
        var (_, _, _, others) = await Start();

        foreach (var parentId in new[] { ids["Shop"], ids["Test"], others["Shop"], Guid.NewGuid() })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsJsonAsync($"/drafts/{ids["Shop"]}", new { parentId })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/batches/{batch}/drafts", new { title = "a", parentId = others["Shop"] })).StatusCode);
    }

    [Fact]
    public async Task Two_moves_at_once_never_make_a_circle()
    {
        var (client, _, batch, ids) = await Start();
        await client.PatchAsJsonAsync($"/drafts/{ids["Pay"]}", new { parentId = (Guid?)null }).Read();

        var moves = await Task.WhenAll(
            client.PatchAsJsonAsync($"/drafts/{ids["Pay"]}", new { parentId = ids["Shop"] }),
            client.PatchAsJsonAsync($"/drafts/{ids["Shop"]}", new { parentId = ids["Pay"] }));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.BadRequest], moves.Select(m => m.StatusCode).Order());
    }

    [Theory]
    [InlineData("""{"title":" "}""")]
    [InlineData("""{"title":"a\u0000b"}""")]
    [InlineData("""{"title":"a","description":"a\u0000b"}""")]
    [InlineData("""{"title":"a","estimateHours":-1}""")]
    [InlineData("""{"title":"a","priority":99}""")]
    [InlineData("""{"title":"a","duplicateChoice":99}""", false)]
    [InlineData("""{"title":"a","duplicateChoice":"Merge"}""", false)]
    public async Task Bad_input_is_rejected(string body, bool alsoOnAdd = true)
    {
        var (client, _, batch, ids) = await Start();
        StringContent Body() => new(body, Encoding.UTF8, "application/json");

        if (alsoOnAdd) Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync($"/batches/{batch}/drafts", Body())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsync($"/drafts/{ids["Pay"]}", Body())).StatusCode);
    }

    [Fact]
    public async Task Field_that_is_switched_off_is_hidden_and_cannot_be_changed()
    {
        var (client, project, batch, ids) = await Start();
        await client.PatchAsJsonAsync($"/projects/{project}", new { estimateOn = false }).Read();

        Assert.Equal(JsonValueKind.Null, (await Read(client, batch))["Pay"].GetProperty("estimateHours").ValueKind);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsJsonAsync($"/drafts/{ids["Pay"]}", new { estimateHours = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/batches/{batch}/drafts", new { title = "a", estimateHours = 1 })).StatusCode);
    }

    [Fact]
    public async Task Drafts_need_a_login_and_a_project_that_is_not_deleted()
    {
        var (client, project, batch, ids) = await Start();
        async Task All(HttpClient by, HttpStatusCode expected)
        {
            Assert.Equal(expected, (await by.GetAsync($"/projects/{project}/batches")).StatusCode);
            Assert.Equal(expected, (await by.GetAsync($"/batches/{batch}")).StatusCode);
            Assert.Equal(expected, (await by.PostAsJsonAsync($"/batches/{batch}/drafts", new { title = "a" })).StatusCode);
            Assert.Equal(expected, (await by.PatchAsJsonAsync($"/drafts/{ids["Pay"]}", new { title = "a" })).StatusCode);
            Assert.Equal(expected, (await by.DeleteAsync($"/drafts/{ids["Pay"]}")).StatusCode);
        }
        await All(app.CreateClient(), HttpStatusCode.Unauthorized);
        await client.DeleteAsync($"/projects/{project}");
        await All(client, HttpStatusCode.NotFound);
    }
}
