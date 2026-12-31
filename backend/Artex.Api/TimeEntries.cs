using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using System.Security.Claims;
using Artex.Api.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

public class NewTimeEntry
{
    [Range(0.01, 24)]
    public required decimal Hours { get; init; }
    public required DateOnly WorkDate { get; init; }
}

// A field that is left out stays as it is.
public record TimeEntryEdit([property: Range(0.01, 24)] decimal? Hours = null, DateOnly? WorkDate = null);

public record TimeEntryView(Guid Id, Guid TaskId, UserRef User, decimal Hours, DateOnly WorkDate, DateTime LoggedAt);

static class TimeEntries
{
    static readonly Expression<Func<TimeEntry, TimeEntryView>> View = e => new(
        e.Id, e.TaskId, new(e.User!.ArkosUserId, e.User.DisplayName), e.Hours, e.WorkDate, e.LoggedAt);

    public static void MapTimeEntries(this IEndpointRouteBuilder api)
    {
        // When the project has switched time spent off, the list is empty: the entries are hidden and kept.
        api.MapGet("/tasks/{id:guid}/time", async Task<Results<Ok<Page<TimeEntryView>>, NotFound>> (Guid id, [AsParameters] PageQuery page, ArtexDbContext db, CancellationToken cancel) =>
            await db.Tasks.AnyAsync(t => t.Id == id, cancel)
                ? TypedResults.Ok(await db.TimeEntries.Where(e => e.TaskId == id && e.Task!.Project!.TimeSpentOn)
                    .OrderByDescending(e => e.WorkDate).ThenByDescending(e => e.Id).Select(View).ToPage(page, cancel))
                : TypedResults.NotFound());

        api.MapPost("/tasks/{id:guid}/time", async Task<Results<Created<TimeEntryView>, NotFound, ValidationProblem>> (Guid id, NewTimeEntry input, ClaimsPrincipal user, ArtexDbContext db, CancellationToken cancel) =>
        {
            if (await db.Tasks.Where(t => t.Id == id).Select(t => t.Project).SingleOrDefaultAsync(cancel) is not { } project) return TypedResults.NotFound();
            if (Problems(project, input.Hours, input.WorkDate) is { } problems) return problems;
            var entry = new TimeEntry
            {
                TaskId = id,
                UserId = user.Id(),
                Hours = input.Hours,
                WorkDate = input.WorkDate,
                LoggedAt = DateTime.UtcNow,
            };
            db.Add(entry);
            await db.SaveWithHistory(user.Id(), cancel);
            return TypedResults.Created($"/time/{entry.Id}", await Find(db, entry.Id, cancel));
        });

        api.MapPatch("/time/{id:guid}", async Task<Results<Ok<TimeEntryView>, NotFound, ValidationProblem>> (Guid id, TimeEntryEdit input, ClaimsPrincipal user, ArtexDbContext db, CancellationToken cancel) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancel);
            if (await Lock(db, id, cancel) is not { } entry) return TypedResults.NotFound();
            if (Problems(entry.Task!.Project!, input.Hours, input.WorkDate) is { } problems) return problems;
            entry.Hours = input.Hours ?? entry.Hours;
            entry.WorkDate = input.WorkDate ?? entry.WorkDate;
            await db.SaveWithHistory(user.Id(), cancel);
            await transaction.CommitAsync(cancel);
            return TypedResults.Ok(await Find(db, id, cancel));
        });

        api.MapDelete("/time/{id:guid}", async Task<Results<NoContent, NotFound, ValidationProblem>> (Guid id, ClaimsPrincipal user, ArtexDbContext db, CancellationToken cancel) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancel);
            if (await Lock(db, id, cancel) is not { } entry) return TypedResults.NotFound();
            if (Problems(entry.Task!.Project!, null, null) is { } problems) return problems;
            entry.DeletedAt = DateTime.UtcNow;
            await db.SaveWithHistory(user.Id(), cancel);
            await transaction.CommitAsync(cancel);
            return TypedResults.NoContent();
        });
    }

    // Two changes at once wait for each other, so that the history holds the right old value.
    static Task<TimeEntry?> Lock(ArtexDbContext db, Guid id, CancellationToken cancel) =>
        db.TimeEntries.FromSql($"""SELECT * FROM "TimeEntries" WHERE "Id" = {id} FOR NO KEY UPDATE""")
            .Include(e => e.Task!.Project).SingleOrDefaultAsync(cancel);

    static Task<TimeEntryView?> Find(ArtexDbContext db, Guid id, CancellationToken cancel) =>
        db.TimeEntries.Where(e => e.Id == id).Select(View).SingleOrDefaultAsync(cancel);

    static ValidationProblem? Problems(Project project, decimal? hours, DateOnly? workDate)
    {
        var errors = new Dictionary<string, string[]>();
        if (!project.TimeSpentOn) errors["TimeSpent"] = ["Time spent is switched off in the project."];
        // The database would round it without a word.
        if (hours is { } h && decimal.Round(h, 2) != h) errors["Hours"] = ["Hours can have at most two decimals."];
        // One day of room, because the user's day can start before the UTC day.
        if (workDate < new DateOnly(2000, 1, 1) || workDate > DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1))
        {
            errors["WorkDate"] = ["The work date cannot be before 2000 or in the future."];
        }
        return errors.Count == 0 ? null : TypedResults.ValidationProblem(errors);
    }
}
