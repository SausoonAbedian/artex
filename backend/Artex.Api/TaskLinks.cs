using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Artex.Api.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

public class NewLink
{
    [EnumDataType(typeof(LinkType))]
    public required LinkType Type { get; init; }
    public required Guid TaskId { get; init; }
}

public record LinkView(Guid Id, LinkSide Type, TaskRef Task);

static class TaskLinks
{
    public static void MapTaskLinks(this IEndpointRouteBuilder api)
    {
        api.MapPost("/tasks/{id:guid}/links", async Task<Results<Created<LinkView>, NotFound, ValidationProblem>> (Guid id, NewLink input, ClaimsPrincipal user, ArtexDbContext db, CancellationToken cancel) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancel);
            // Without this lock, two links added at once could make a loop.
            if (await Tasks.LockProject(db, id, cancel) is not { } project) return TypedResults.NotFound();
            var other = await db.Tasks.Where(t => t.Id == input.TaskId && t.ProjectId == project.Id).Select(t => new TaskRef(t.Id, t.Title)).SingleOrDefaultAsync(cancel);
            if (other is null) return Problem(nameof(input.TaskId), "There is no such task in this project.");
            if (other.Id == id) return Problem(nameof(input.TaskId), "A task cannot link to itself.");
            if (await Exists(db, id, input.Type, other.Id, cancel))
            {
                return Problem(nameof(input.TaskId), "These tasks already have this link.");
            }
            if (input.Type == LinkType.BlockedBy && await IsBlockedBy(db, other.Id, id, cancel))
            {
                return Problem(nameof(input.TaskId), "That task already waits for this one, directly or through other tasks.");
            }
            var link = new TaskLink { FromTaskId = id, ToTaskId = other.Id, Type = input.Type };
            db.Add(link);
            await db.SaveWithHistory(user.Id(), cancel);
            await transaction.CommitAsync(cancel);
            return TypedResults.Created($"/links/{link.Id}", new LinkView(link.Id, link.SideOf(id), other));
        });

        api.MapDelete("/links/{id:guid}", async Task<Results<NoContent, NotFound>> (Guid id, ClaimsPrincipal user, ArtexDbContext db, CancellationToken cancel) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancel);
            // Read again after the lock: another call may have removed the link in the meantime.
            if (await db.TaskLinks.Where(l => l.Id == id).Select(l => (Guid?)l.FromTaskId).SingleOrDefaultAsync(cancel) is not { } taskId
                || await Tasks.LockProject(db, taskId, cancel) is null
                || await db.TaskLinks.SingleOrDefaultAsync(l => l.Id == id, cancel) is not { } link) return TypedResults.NotFound();
            db.Remove(link);
            await db.SaveWithHistory(user.Id(), cancel);
            await transaction.CommitAsync(cancel);
            return TypedResults.NoContent();
        });
    }

    public static Task<bool> Exists(ArtexDbContext db, Guid fromId, LinkType type, Guid toId, CancellationToken cancel) =>
        db.TaskLinks.AnyAsync(l => l.Type == type && ((l.FromTaskId == fromId && l.ToTaskId == toId)
            || (l.Type == LinkType.RelatedTo && l.FromTaskId == toId && l.ToTaskId == fromId)), cancel);

    static ValidationProblem Problem(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    static Task<bool> IsBlockedBy(ArtexDbContext db, Guid taskId, Guid possibleBlockerId, CancellationToken cancel) =>
        db.Database.SqlQuery<Guid>($"""
            WITH RECURSIVE blockers AS (
                SELECT {taskId} AS "Id"
                UNION
                SELECT l."ToTaskId" FROM "TaskLinks" l JOIN blockers b ON l."FromTaskId" = b."Id" WHERE l."Type" = {(int)LinkType.BlockedBy}
            )
            SELECT "Id" AS "Value" FROM blockers
            """).ContainsAsync(possibleBlockerId, cancel);
}
