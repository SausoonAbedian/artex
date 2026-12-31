using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using System.Security.Claims;
using Artex.Api.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

public class NewDraft : DraftFields
{
    [Required, PlainText, StringLength(200)]
    public required string Title { get; init; }
}

// A field that is left out stays as it is.
public class DraftEdit : DraftFields
{
    [PlainText, StringLength(200)]
    public string? Title { get; init; }
    // Null takes the choice back.
    [EnumDataType(typeof(DuplicateChoice))]
    public DuplicateChoice? DuplicateChoice { get; init => field = Sent(value); }
}

public class Redo
{
    [Required, PlainText, StringLength(2_000)]
    public required string Note { get; init; }
}

public record BatchRow(Guid Id, Guid ProjectId, Guid DocumentVersionId, DateTime CreatedAt, bool DuplicatesChecked, UserRef? ApprovedBy, DateTime? ApprovedAt);

public record BatchView : BatchRow
{
    public BatchView(BatchRow row) : base(row) { }
    public required Page<DraftView> Drafts { get; init; }
}

public record DuplicateView(TaskRef Task, MatchCertainty Certainty, string Reason, DuplicateChoice? Choice);
public record DraftLinkView(LinkSide Type, TaskRef Draft);

public record DraftView(
    Guid Id, Guid BatchId, Guid? ParentId, string Title, string Description, int? SourceLine,
    decimal? EstimateHours, DateOnly? Deadline, Priority? Priority, Difficulty? Difficulty,
    DuplicateView? LooksLike, List<DraftLinkView> Links);

static class Drafts
{
    static readonly Expression<Func<DraftBatch, BatchRow>> Row = b => new(b.Id, b.ProjectId, b.DocumentVersionId, b.CreatedAt, b.DuplicatesChecked,
        b.ApprovedBy == null ? null : new(b.ApprovedBy.ArkosUserId, b.ApprovedBy.DisplayName), b.ApprovedAt);

    public static void MapDrafts(this IEndpointRouteBuilder api)
    {
        api.MapGet("/projects/{id:guid}/batches", async Task<Results<Ok<Page<BatchRow>>, NotFound>> (Guid id, [AsParameters] PageQuery page, ArtexDbContext db, CancellationToken cancel) =>
            await db.Projects.AnyAsync(p => p.Id == id, cancel)
                ? TypedResults.Ok(await db.DraftBatches.Where(b => b.ProjectId == id).OrderByDescending(b => b.CreatedAt).ThenBy(b => b.Id).Select(Row).ToPage(page, cancel))
                : TypedResults.NotFound());

        // The page counts for the drafts.
        api.MapGet("/batches/{id:guid}", async Task<Results<Ok<BatchView>, NotFound>> (Guid id, [AsParameters] PageQuery page, ArtexDbContext db, CancellationToken cancel) =>
            await db.DraftBatches.Where(b => b.Id == id).Select(Row).SingleOrDefaultAsync(cancel) is { } batch
                // In the order of the document. What a person added comes last.
                ? TypedResults.Ok(new BatchView(batch) { Drafts = await View(db, db.DraftTasks.Where(t => t.BatchId == id).OrderBy(t => t.SourceLine).ThenBy(t => t.Id)).ToPage(page, cancel) })
                : TypedResults.NotFound());

        api.MapPost("/batches/{id:guid}/drafts", async Task<Results<Created<DraftView>, NotFound, ValidationProblem, ProblemHttpResult>> (Guid id, NewDraft input, ClaimsPrincipal user, ArtexDbContext db, CancellationToken cancel) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancel);
            if (await LockProject(db, id, cancel) is not { } project) return TypedResults.NotFound();
            if (await IsApproved(db, id, cancel)) return Approved();
            var draft = new DraftTask { BatchId = id, Title = input.Title, Description = "" };
            if (await Problems(db, input, project, draft, cancel) is { } problems) return problems;
            Apply(input, draft);
            db.Add(draft);
            await db.SaveWithHistory(user.Id(), cancel);
            await transaction.CommitAsync(cancel);
            return TypedResults.Created($"/drafts/{draft.Id}", await Find(db, draft.Id, cancel));
        }).ProducesProblem(409);

        api.MapPatch("/drafts/{id:guid}", async Task<Results<Ok<DraftView>, NotFound, ValidationProblem, ProblemHttpResult>> (Guid id, DraftEdit input, ClaimsPrincipal user, ArtexDbContext db, CancellationToken cancel) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancel);
            if (await LockDraft(db, id, cancel) is not { } draft) return TypedResults.NotFound();
            if (draft.Batch!.ApprovedAt is not null) return Approved();
            if (await Problems(db, input, draft.Batch!.Project!, draft, cancel) is { } problems) return problems;
            if (input.Has(nameof(input.DuplicateChoice)))
            {
                if (draft.LooksLikeTaskId is null)
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]> { [nameof(input.DuplicateChoice)] = ["This draft is not marked as a duplicate."] });
                }
                draft.DuplicateChoice = input.DuplicateChoice;
            }
            draft.Title = input.Title ?? draft.Title;
            Apply(input, draft);
            await db.SaveWithHistory(user.Id(), cancel);
            await transaction.CommitAsync(cancel);
            return TypedResults.Ok(await Find(db, id, cancel));
        }).ProducesProblem(409);

        api.MapDelete("/drafts/{id:guid}", async Task<Results<NoContent, NotFound, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, ArtexDbContext db, CancellationToken cancel) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancel);
            if (await LockDraft(db, id, cancel) is not { } draft) return TypedResults.NotFound();
            if (draft.Batch!.ApprovedAt is not null) return Approved();
            draft.DeletedAt = DateTime.UtcNow;
            // Only this draft goes: what is under it moves one level up.
            foreach (var child in await db.DraftTasks.Where(t => t.ParentId == id).ToListAsync(cancel)) child.ParentId = draft.ParentId;
            await db.SaveWithHistory(user.Id(), cancel);
            await transaction.CommitAsync(cancel);
            return TypedResults.NoContent();
        }).ProducesProblem(409);

        // The AI redoes this draft and everything under it. The drafts change when the job is done.
        api.MapPost("/drafts/{id:guid}/redo", async Task<Results<Created<JobView>, NotFound, ValidationProblem, ProblemHttpResult>> (Guid id, Redo input, ClaimsPrincipal user, ArtexDbContext db, CancellationToken cancel) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancel);
            if (await LockDraft(db, id, cancel) is not { } draft) return TypedResults.NotFound();
            if (draft.Batch!.ApprovedAt is not null) return Approved();
            var job = new Job { DocumentVersionId = draft.Batch!.DocumentVersionId, DraftId = id, Note = input.Note, CreatedById = user.Id(), CreatedAt = DateTime.UtcNow };
            db.Add(job);
            if (!await Jobs.Queue(db, user, cancel)) return Jobs.Busy();
            await transaction.CommitAsync(cancel);
            return TypedResults.Created($"/jobs/{job.Id}", await Jobs.Find(db, job.Id, cancel));
        }).ProducesProblem(409);

        // All or nothing, and only once: a second click waits for the lock and then finds the batch approved.
        api.MapPost("/batches/{id:guid}/approve", async Task<Results<Ok<BatchRow>, NotFound, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, ArtexDbContext db, CancellationToken cancel) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancel);
            if (await LockProject(db, id, cancel) is null) return TypedResults.NotFound();
            var batch = await db.DraftBatches.SingleAsync(b => b.Id == id, cancel);
            if (batch.ApprovedAt is not null) return Approved();
            if (await db.AiJobs.AnyAsync(j => j.DocumentVersionId == batch.DocumentVersionId && (j.Status == JobStatus.Waiting || j.Status == JobStatus.Running), cancel)) return Jobs.Busy();
            // The person decides about each mark; approving must not decide for them.
            if (await db.DraftTasks.CountAsync(t => t.BatchId == id && t.LooksLikeTaskId != null && t.DuplicateChoice == null, cancel) is > 0 and var open)
            {
                return TypedResults.Problem($"Drafts that look like an existing task and still need a choice: {open}.", statusCode: 409);
            }
            await Approval.Apply(db, batch, user.Id(), cancel);
            await db.SaveWithHistory(user.Id(), cancel);
            await transaction.CommitAsync(cancel);
            return TypedResults.Ok(await db.DraftBatches.Where(b => b.Id == id).Select(Row).SingleAsync(cancel));
        }).ProducesProblem(409);
    }

    public static Task<bool> IsApproved(ArtexDbContext db, Guid batchId, CancellationToken cancel) => db.DraftBatches.AnyAsync(b => b.Id == batchId && b.ApprovedAt != null, cancel);

    public static ProblemHttpResult Approved() => TypedResults.Problem("This batch is approved: its drafts are tasks now.", statusCode: 409);

    // A field that the project has switched off is not sent.
    static IQueryable<DraftView> View(ArtexDbContext db, IQueryable<DraftTask> drafts) => drafts.Select(t => new DraftView(
        t.Id, t.BatchId, t.ParentId, t.Title, t.Description, t.SourceLine,
        t.Batch!.Project!.EstimateOn ? t.EstimateHours : null,
        t.Batch.Project.DeadlineOn ? t.Deadline : null,
        t.Batch.Project.PriorityOn ? t.Priority : null,
        t.Batch.Project.DifficultyOn ? t.Difficulty : null,
        t.LooksLikeTask == null ? null : new(new(t.LooksLikeTask.Id, t.LooksLikeTask.Title), t.MatchCertainty!.Value, t.MatchReason!, t.DuplicateChoice),
        db.DraftLinks.Where(l => l.FromDraftId == t.Id || l.ToDraftId == t.Id).OrderBy(l => l.Id).Select(l => new DraftLinkView(
            l.Type == LinkType.RelatedTo ? LinkSide.RelatedTo : l.FromDraftId == t.Id ? LinkSide.BlockedBy : LinkSide.Blocks,
            l.FromDraftId == t.Id ? new(l.ToDraft!.Id, l.ToDraft.Title) : new(l.FromDraft!.Id, l.FromDraft.Title))).ToList()));

    static Task<DraftView> Find(ArtexDbContext db, Guid id, CancellationToken cancel) => View(db, db.DraftTasks.Where(t => t.Id == id)).SingleAsync(cancel);

    // Edits in one project wait for each other, as they do for tasks.
    public static Task<Project?> LockProject(ArtexDbContext db, Guid batchId, CancellationToken cancel) =>
        db.Projects.FromSql($"""
            SELECT p.* FROM "Projects" p JOIN "DraftBatches" b ON b."ProjectId" = p."Id"
            WHERE b."Id" = {batchId} FOR NO KEY UPDATE OF p
            """).SingleOrDefaultAsync(cancel);

    static async Task<DraftTask?> LockDraft(ArtexDbContext db, Guid id, CancellationToken cancel)
    {
        await LockProject(db, await db.DraftTasks.Where(t => t.Id == id).Select(t => t.BatchId).SingleOrDefaultAsync(cancel), cancel);
        // Read after the lock: another call may have removed the draft in the meantime.
        return await db.DraftTasks.Include(t => t.Batch!.Project).SingleOrDefaultAsync(t => t.Id == id, cancel);
    }

    static void Apply(DraftFields input, DraftTask draft)
    {
        draft.Description = input.Description ?? draft.Description;
        if (input.Has(nameof(input.ParentId))) draft.ParentId = input.ParentId;
        if (input.Has(nameof(input.EstimateHours))) draft.EstimateHours = input.EstimateHours;
        if (input.Has(nameof(input.Deadline))) draft.Deadline = input.Deadline;
        if (input.Has(nameof(input.Priority))) draft.Priority = input.Priority;
        if (input.Has(nameof(input.Difficulty))) draft.Difficulty = input.Difficulty;
    }

    static async Task<ValidationProblem?> Problems(ArtexDbContext db, DraftFields input, Project project, DraftTask draft, CancellationToken cancel)
    {
        var errors = Tasks.FieldsThatAreOff(input, project);
        if (input.ParentId is { } parentId)
        {
            var parents = await db.DraftTasks.Where(t => t.BatchId == draft.BatchId).Select(t => new { t.Id, t.ParentId }).ToDictionaryAsync(t => t.Id, t => t.ParentId, cancel);
            if (!parents.ContainsKey(parentId)) errors[nameof(input.ParentId)] = ["There is no such draft in this batch."];
            for (Guid? above = parentId; above is { } id && parents.ContainsKey(id); above = parents[id])
            {
                if (id != draft.Id) continue;
                errors[nameof(input.ParentId)] = ["A draft cannot go under itself or under one of its own children."];
                break;
            }
        }
        return errors.Count == 0 ? null : TypedResults.ValidationProblem(errors);
    }
}
