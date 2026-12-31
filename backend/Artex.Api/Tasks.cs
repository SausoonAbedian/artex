using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text.Json;
using Artex.Api.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

// What a task and a draft of a task have in common.
public abstract class DraftFields
{
    readonly HashSet<string> sent = [];

    [PlainText(AllowBlank = true), StringLength(20_000)]
    public string? Description { get; init; }

    // These can be emptied with null, so an edit must tell null from left out.
    public Guid? ParentId { get; init => field = Sent(value); }
    [Range(0, 100_000)]
    public decimal? EstimateHours { get; init => field = Sent(value); }
    public DateOnly? Deadline { get; init => field = Sent(value); }
    [EnumDataType(typeof(Priority))]
    public Priority? Priority { get; init => field = Sent(value); }
    [EnumDataType(typeof(Difficulty))]
    public Difficulty? Difficulty { get; init => field = Sent(value); }

    public bool Has(string property) => sent.Contains(property);

    protected T Sent<T>(T value, [CallerMemberName] string property = "")
    {
        sent.Add(property);
        return value;
    }
}

public abstract class TaskFields : DraftFields
{
    public Guid? AssignedToId { get; init => field = Sent(value); }
}

public class NewTask : TaskFields
{
    [Required, PlainText, StringLength(200)]
    public required string Title { get; init; }
}

// A field that is left out stays as it is.
public class TaskEdit : TaskFields
{
    [PlainText, StringLength(200)]
    public string? Title { get; init; }
}

public class StatusChange : IValidatableObject
{
    [EnumDataType(typeof(TaskItemStatus))]
    public required TaskItemStatus Status { get; init; }
    [PlainText, StringLength(500)]
    public string? CancelReason { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (Status == TaskItemStatus.Cancelled && CancelReason is null) yield return new("A cancelled task needs a reason.", [nameof(CancelReason)]);
        if (Status != TaskItemStatus.Cancelled && CancelReason is not null) yield return new("Only a cancelled task has a reason.", [nameof(CancelReason)]);
    }
}

public class Supersede
{
    [Required, PlainText, StringLength(500)]
    public required string Reason { get; init; }
    public required Guid ReplacedById { get; init; }
}

public record TaskRef(Guid Id, string Title);

public record SourceView(Guid DocumentVersionId, string DocumentName, int Version, int Line);

public record TaskView(
    Guid Id, Guid ProjectId, Guid? ParentId, string Title, string Description, UserRef? AssignedTo,
    TaskItemStatus Status, string? CancelReason, bool Accepted, string? SupersededReason, TaskRef? SupersededBy,
    decimal? EstimateHours, DateOnly? Deadline, Priority? Priority, Difficulty? Difficulty,
    UserRef CreatedBy, DateTime CreatedAt, decimal? TotalHours)
{
    public required Page<TaskRef> Children { get; init; }
    public required Page<LinkView> Links { get; init; }
    public required Page<SourceView> Sources { get; init; }
}

// A task in a list: without the description, which can be long.
public record TaskRow(
    Guid Id, Guid? ParentId, string Title, UserRef? AssignedTo,
    TaskItemStatus Status, string? CancelReason, bool Accepted, bool Superseded,
    decimal? EstimateHours, DateOnly? Deadline, Priority? Priority, Difficulty? Difficulty);

public record TaskFilter(
    [EnumDataType(typeof(TaskItemStatus))] TaskItemStatus? Status = null,
    [PlainText, StringLength(500)] string? CancelReason = null,
    Guid? AssignedToId = null);

public record HistoryView(Guid Id, UserRef User, DateTime Time, string Action, JsonElement? OldValue, JsonElement NewValue);

static class Tasks
{
    // A field that the project has switched off is not sent.
    static readonly Expression<Func<TaskItem, TaskView>> View = t => new(
        t.Id, t.ProjectId, t.ParentId, t.Title, t.Description,
        t.AssignedTo == null ? null : new(t.AssignedTo.ArkosUserId, t.AssignedTo.DisplayName),
        t.Status, t.CancelReason, t.Accepted, t.SupersededReason,
        t.SupersededBy == null ? null : new(t.SupersededBy.Id, t.SupersededBy.Title),
        t.Project!.EstimateOn ? t.EstimateHours : null,
        t.Project.DeadlineOn ? t.Deadline : null,
        t.Project.PriorityOn ? t.Priority : null,
        t.Project.DifficultyOn ? t.Difficulty : null,
        new(t.CreatedBy!.ArkosUserId, t.CreatedBy.DisplayName), t.CreatedAt,
        t.Project.TimeSpentOn ? 0 : null) { Children = null!, Links = null!, Sources = null! }; // Find adds these three and the hours.

    static readonly Expression<Func<TaskItem, TaskRow>> Row = t => new(
        t.Id, t.ParentId, t.Title,
        t.AssignedTo == null ? null : new(t.AssignedTo.ArkosUserId, t.AssignedTo.DisplayName),
        t.Status, t.CancelReason, t.Accepted, t.SupersededReason != null,
        t.Project!.EstimateOn ? t.EstimateHours : null,
        t.Project.DeadlineOn ? t.Deadline : null,
        t.Project.PriorityOn ? t.Priority : null,
        t.Project.DifficultyOn ? t.Difficulty : null);

    public static void MapTasks(this IEndpointRouteBuilder api)
    {
        api.MapGet("/projects/{id:guid}/tasks", async Task<Results<Ok<Page<TaskRow>>, NotFound>> (Guid id, [AsParameters] TaskFilter filter, [AsParameters] PageQuery page, ArtexDbContext db, CancellationToken cancel) =>
        {
            if (!await db.Projects.AnyAsync(p => p.Id == id, cancel)) return TypedResults.NotFound();
            var tasks = db.Tasks.Where(t => t.ProjectId == id);
            if (filter.Status is { } status) tasks = tasks.Where(t => t.Status == status);
            // Part of the reason is enough: "scope change" also finds "Scope change, doc version 2".
            if (filter.CancelReason is { } reason) tasks = tasks.Where(t => t.CancelReason!.ToLower().Contains(reason.ToLower()));
            if (filter.AssignedToId is { } person) tasks = tasks.Where(t => t.AssignedToId == person);
            // The IDs are version 7, so this is oldest first.
            return TypedResults.Ok(await tasks.OrderBy(t => t.Id).Select(Row).ToPage(page, cancel));
        });

        api.MapPost("/projects/{id:guid}/tasks", async Task<Results<Created<TaskView>, NotFound, ValidationProblem>> (Guid id, NewTask input, ClaimsPrincipal user, ArtexDbContext db, CancellationToken cancel) =>
        {
            if (await db.Projects.SingleOrDefaultAsync(p => p.Id == id, cancel) is not { } project) return TypedResults.NotFound();
            if (await Problems(db, input, project, null, cancel) is { } problems) return problems;
            var task = new TaskItem
            {
                ProjectId = id,
                Title = input.Title,
                Description = "",
                CreatedById = user.Id(),
                CreatedAt = DateTime.UtcNow,
            };
            Apply(input, task);
            db.Add(task);
            await db.SaveWithHistory(user.Id(), cancel);
            return TypedResults.Created($"/tasks/{task.Id}", await Find(db, task.Id, new(), cancel));
        });

        api.MapGet("/tasks/{id:guid}", async Task<Results<Ok<TaskView>, NotFound>> (Guid id, [AsParameters] PageQuery page, ArtexDbContext db, CancellationToken cancel) =>
            await Find(db, id, page, cancel) is { } task ? TypedResults.Ok(task) : TypedResults.NotFound());

        api.MapPatch("/tasks/{id:guid}", async Task<Results<Ok<TaskView>, NotFound, ValidationProblem>> (Guid id, TaskEdit input, ClaimsPrincipal user, ArtexDbContext db, CancellationToken cancel) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancel);
            if (await LockProject(db, id, cancel) is not { } project) return TypedResults.NotFound();
            var task = await db.Tasks.SingleAsync(t => t.Id == id, cancel);
            if (await Problems(db, input, project, id, cancel) is { } problems) return problems;
            task.Title = input.Title ?? task.Title;
            Apply(input, task);
            await db.SaveWithHistory(user.Id(), cancel);
            await transaction.CommitAsync(cancel);
            return TypedResults.Ok(await Find(db, id, new(), cancel));
        });

        api.MapPost("/tasks/{id:guid}/status", (Guid id, StatusChange input, ClaimsPrincipal user, ArtexDbContext db, CancellationToken cancel) =>
            Change(db, id, user, task =>
            {
                task.Status = input.Status;
                task.CancelReason = input.CancelReason;
                if (input.Status != TaskItemStatus.Closed)
                {
                    // The work is open again or dropped, so nothing that was said about the finished work holds.
                    task.Accepted = false;
                    task.SupersededReason = null;
                    task.SupersededById = null;
                }
                return Task.FromResult<(string, string)?>(null);
            }, cancel));

        api.MapPost("/tasks/{id:guid}/accept", (Guid id, ClaimsPrincipal user, ArtexDbContext db, CancellationToken cancel) =>
            Change(db, id, user, async task =>
            {
                if (task.Status is TaskItemStatus.Obsolete or TaskItemStatus.Cancelled) return ("Status", "An obsolete or cancelled task cannot be accepted.");
                var children = db.Tasks.Where(t => t.ParentId == id);
                if (!await children.AnyAsync(cancel)) return ("Children", "Only a task with children can be accepted.");
                if (await children.AnyAsync(t => !t.Accepted && (t.Status == TaskItemStatus.New || t.Status == TaskItemStatus.InProgress), cancel))
                {
                    return ("Children", "Some children are not finished yet.");
                }
                task.Accepted = true;
                return null;
            }, cancel));

        api.MapPost("/tasks/{id:guid}/supersede", (Guid id, Supersede input, ClaimsPrincipal user, ArtexDbContext db, CancellationToken cancel) =>
            Change(db, id, user, async task =>
            {
                if (task.Status != TaskItemStatus.Closed) return ("Status", "Only a closed task can be superseded.");
                if (input.ReplacedById == id || !await db.Tasks.AnyAsync(t => t.Id == input.ReplacedById && t.ProjectId == task.ProjectId, cancel))
                {
                    return (nameof(input.ReplacedById), "There is no such other task in this project.");
                }
                task.SupersededReason = input.Reason;
                task.SupersededById = input.ReplacedById;
                if (!await TaskLinks.Exists(db, id, LinkType.RelatedTo, input.ReplacedById, cancel))
                {
                    db.Add(new TaskLink { FromTaskId = id, ToTaskId = input.ReplacedById, Type = LinkType.RelatedTo });
                }
                return null;
            }, cancel));

        api.MapGet("/tasks/{id:guid}/history", async Task<Results<Ok<Page<HistoryView>>, NotFound>> (Guid id, [AsParameters] PageQuery page, ArtexDbContext db, CancellationToken cancel) =>
            await db.Tasks.AnyAsync(t => t.Id == id, cancel)
                ? TypedResults.Ok(await db.History.Where(h => h.ItemId == id).OrderByDescending(h => h.Time).ThenBy(h => h.Id)
                    .Select(h => new HistoryView(h.Id, new(h.User!.ArkosUserId, h.User.DisplayName), h.Time, h.Action, h.OldValue, h.NewValue))
                    .ToPage(page, cancel))
                : TypedResults.NotFound());
    }

    // The change gives back the field and the message when it is not allowed.
    static async Task<Results<Ok<TaskView>, NotFound, ValidationProblem>> Change(
        ArtexDbContext db, Guid id, ClaimsPrincipal user, Func<TaskItem, Task<(string Field, string Message)?>> change, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        if (await LockProject(db, id, cancel) is null) return TypedResults.NotFound();
        if (await change(await db.Tasks.SingleAsync(t => t.Id == id, cancel)) is var (field, message))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });
        }
        await db.SaveWithHistory(user.Id(), cancel);
        await transaction.CommitAsync(cancel);
        return TypedResults.Ok(await Find(db, id, new(), cancel));
    }

    // The page counts for the children, for the links and for the sources.
    static async Task<TaskView?> Find(ArtexDbContext db, Guid id, PageQuery page, CancellationToken cancel) =>
        await db.Tasks.Where(t => t.Id == id).Select(View).SingleOrDefaultAsync(cancel) is { } task
            ? task with
            {
                Children = await db.Tasks.Where(t => t.ParentId == id).OrderBy(t => t.Id).Select(t => new TaskRef(t.Id, t.Title)).ToPage(page, cancel),
                Links = await db.TaskLinks.Where(l => l.FromTaskId == id || l.ToTaskId == id).OrderBy(l => l.Id)
                    .Select(l => new LinkView(l.Id, l.SideOf(id), l.FromTaskId == id ? new(l.ToTask!.Id, l.ToTask.Title) : new(l.FromTask!.Id, l.FromTask.Title)))
                    .ToPage(page, cancel),
                Sources = await db.TaskSources.Where(s => s.TaskId == id).OrderBy(s => s.DocumentVersionId).ThenBy(s => s.Line)
                    .Select(s => new SourceView(s.DocumentVersionId, s.DocumentVersion!.Document!.Name, s.DocumentVersion.Number, s.Line)).ToPage(page, cancel),
                TotalHours = task.TotalHours is null ? null : await TotalHours(db, id, cancel),
            }
            : null;

    // The task's own entries and those of every task under it.
    static Task<decimal> TotalHours(ArtexDbContext db, Guid taskId, CancellationToken cancel) =>
        db.Database.SqlQuery<decimal>($"""
            WITH RECURSIVE down AS (
                SELECT "Id" FROM "Tasks" WHERE "Id" = {taskId}
                UNION
                SELECT t."Id" FROM "Tasks" t JOIN down ON t."ParentId" = down."Id"
            )
            SELECT COALESCE(SUM(e."Hours"), 0) AS "Value"
            FROM "TimeEntries" e JOIN down ON e."TaskId" = down."Id" WHERE e."DeletedAt" IS NULL
            """).SingleAsync(cancel);

    // Edits in one project wait for each other: two moves at once could otherwise put two tasks under each other,
    // and two edits at once could save a wrong old value in the history.
    // New tasks do not wait, because this lock lets rows that point to the project in.
    public static Task<Project?> LockProject(ArtexDbContext db, Guid taskId, CancellationToken cancel) =>
        db.Projects.FromSql($"""
            SELECT p.* FROM "Projects" p JOIN "Tasks" t ON t."ProjectId" = p."Id"
            WHERE t."Id" = {taskId} FOR NO KEY UPDATE OF p
            """).SingleOrDefaultAsync(cancel);

    static Task<bool> IsSameOrUnder(ArtexDbContext db, Guid taskId, Guid possibleParentId, CancellationToken cancel) =>
        db.Database.SqlQuery<Guid>($"""
            WITH RECURSIVE up AS (
                SELECT "Id", "ParentId" FROM "Tasks" WHERE "Id" = {taskId}
                UNION
                SELECT t."Id", t."ParentId" FROM "Tasks" t JOIN up ON t."Id" = up."ParentId"
            )
            SELECT "Id" AS "Value" FROM up
            """).ContainsAsync(possibleParentId, cancel);

    static void Apply(TaskFields input, TaskItem task)
    {
        task.Description = input.Description ?? task.Description;
        if (input.Has(nameof(input.ParentId))) task.ParentId = input.ParentId;
        if (input.Has(nameof(input.AssignedToId))) task.AssignedToId = input.AssignedToId;
        if (input.Has(nameof(input.EstimateHours))) task.EstimateHours = input.EstimateHours;
        if (input.Has(nameof(input.Deadline))) task.Deadline = input.Deadline;
        if (input.Has(nameof(input.Priority))) task.Priority = input.Priority;
        if (input.Has(nameof(input.Difficulty))) task.Difficulty = input.Difficulty;
    }

    public static Dictionary<string, string[]> FieldsThatAreOff(DraftFields input, Project project)
    {
        var errors = new Dictionary<string, string[]>();
        // Nobody can see a field that is off, so a change to it, even to null, would go unnoticed.
        foreach (var (field, on) in new[]
        {
            (nameof(input.EstimateHours), project.EstimateOn), (nameof(input.Deadline), project.DeadlineOn),
            (nameof(input.Priority), project.PriorityOn), (nameof(input.Difficulty), project.DifficultyOn),
        })
        {
            if (!on && input.Has(field)) errors[field] = ["This field is switched off in the project."];
        }
        return errors;
    }

    static async Task<ValidationProblem?> Problems(ArtexDbContext db, TaskFields input, Project project, Guid? taskId, CancellationToken cancel)
    {
        var errors = FieldsThatAreOff(input, project);
        if (input.AssignedToId is { } person && !await db.Users.AnyAsync(u => u.ArkosUserId == person, cancel))
        {
            errors[nameof(input.AssignedToId)] = ["There is no such user."];
        }
        if (input.ParentId is { } parentId)
        {
            if (!await db.Tasks.AnyAsync(t => t.Id == parentId && t.ProjectId == project.Id, cancel))
            {
                errors[nameof(input.ParentId)] = ["There is no such task in this project."];
            }
            else if (taskId is { } id && await IsSameOrUnder(db, parentId, id, cancel))
            {
                errors[nameof(input.ParentId)] = ["A task cannot go under itself or under one of its own children."];
            }
        }
        return errors.Count == 0 ? null : TypedResults.ValidationProblem(errors);
    }
}
