using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using System.Security.Claims;
using Artex.Api.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

public record NewProject(
    [property: Required, PlainText, StringLength(200)] string Name,
    bool EstimateOn = false, bool DeadlineOn = false, bool PriorityOn = false, bool TimeSpentOn = false, bool DifficultyOn = false);

// A field that is left out stays as it is.
public record ProjectEdit(
    [property: PlainText, StringLength(200)] string? Name = null,
    bool? EstimateOn = null, bool? DeadlineOn = null, bool? PriorityOn = null, bool? TimeSpentOn = null, bool? DifficultyOn = null);

public record ProjectView(
    Guid Id, string Name,
    bool EstimateOn, bool DeadlineOn, bool PriorityOn, bool TimeSpentOn, bool DifficultyOn,
    UserRef CreatedBy, DateTime CreatedAt);

static class Projects
{
    static readonly Expression<Func<Project, ProjectView>> View = p => new(
        p.Id, p.Name, p.EstimateOn, p.DeadlineOn, p.PriorityOn, p.TimeSpentOn, p.DifficultyOn,
        new(p.CreatedBy!.ArkosUserId, p.CreatedBy.DisplayName), p.CreatedAt);

    public static void MapProjects(this IEndpointRouteBuilder api)
    {
        api.MapGet("/projects", (ArtexDbContext db, [AsParameters] PageQuery page, CancellationToken cancel) =>
            // The IDs are version 7, so this is newest first.
            db.Projects.OrderByDescending(p => p.Id).Select(View).ToPage(page, cancel));

        api.MapGet("/projects/{id:guid}", async Task<Results<Ok<ProjectView>, NotFound>> (Guid id, ArtexDbContext db, CancellationToken cancel) =>
            await Find(db, id, cancel) is { } project ? TypedResults.Ok(project) : TypedResults.NotFound());

        api.MapPost("/projects", async (NewProject input, ClaimsPrincipal user, ArtexDbContext db, CancellationToken cancel) =>
        {
            var project = new Project
            {
                Name = input.Name,
                EstimateOn = input.EstimateOn,
                DeadlineOn = input.DeadlineOn,
                PriorityOn = input.PriorityOn,
                TimeSpentOn = input.TimeSpentOn,
                DifficultyOn = input.DifficultyOn,
                CreatedById = user.Id(),
                CreatedAt = DateTime.UtcNow,
            };
            db.Add(project);
            await db.SaveWithHistory(user.Id(), cancel);
            return TypedResults.Created($"/projects/{project.Id}", await Find(db, project.Id, cancel));
        });

        api.MapPatch("/projects/{id:guid}", async Task<Results<Ok<ProjectView>, NotFound>> (Guid id, ProjectEdit input, ClaimsPrincipal user, ArtexDbContext db, CancellationToken cancel) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancel);
            if (await Lock(db, id, cancel) is not { } project) return TypedResults.NotFound();
            project.Name = input.Name ?? project.Name;
            project.EstimateOn = input.EstimateOn ?? project.EstimateOn;
            project.DeadlineOn = input.DeadlineOn ?? project.DeadlineOn;
            project.PriorityOn = input.PriorityOn ?? project.PriorityOn;
            project.TimeSpentOn = input.TimeSpentOn ?? project.TimeSpentOn;
            project.DifficultyOn = input.DifficultyOn ?? project.DifficultyOn;
            await db.SaveWithHistory(user.Id(), cancel);
            await transaction.CommitAsync(cancel);
            return TypedResults.Ok(await Find(db, id, cancel));
        });

        api.MapDelete("/projects/{id:guid}", async Task<Results<NoContent, NotFound>> (Guid id, ClaimsPrincipal user, ArtexDbContext db, CancellationToken cancel) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancel);
            if (await Lock(db, id, cancel) is not { } project) return TypedResults.NotFound();
            project.DeletedAt = DateTime.UtcNow;
            await db.SaveWithHistory(user.Id(), cancel);
            await transaction.CommitAsync(cancel);
            return TypedResults.NoContent();
        });
    }

    // Two changes at once wait for each other, so that the history holds the right old value.
    static Task<Project?> Lock(ArtexDbContext db, Guid id, CancellationToken cancel) =>
        db.Projects.FromSql($"""SELECT * FROM "Projects" WHERE "Id" = {id} FOR NO KEY UPDATE""").SingleOrDefaultAsync(cancel);

    static Task<ProjectView?> Find(ArtexDbContext db, Guid id, CancellationToken cancel) =>
        db.Projects.Where(p => p.Id == id).Select(View).SingleOrDefaultAsync(cancel);
}
