using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using Artex.Api.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

public abstract class TaskFields
{
    readonly HashSet<string> sent = [];

    [PlainText(AllowBlank = true), StringLength(20_000)]
    public string? Description { get; init; }

    // These can be emptied with null, so an edit must tell null from left out.
    public Guid? AssignedToId { get; init => field = Sent(value); }
    [Range(0, 100_000)]
    public decimal? EstimateHours { get; init => field = Sent(value); }
    public DateOnly? Deadline { get; init => field = Sent(value); }
    [EnumDataType(typeof(Priority))]
    public Priority? Priority { get; init => field = Sent(value); }
    [EnumDataType(typeof(Difficulty))]
    public Difficulty? Difficulty { get; init => field = Sent(value); }

    public bool Has(string property) => sent.Contains(property);

    T Sent<T>(T value, [CallerMemberName] string property = "")
    {
        sent.Add(property);
        return value;
    }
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

public record TaskView(
    Guid Id, Guid ProjectId, string Title, string Description, UserRef? AssignedTo,
    decimal? EstimateHours, DateOnly? Deadline, Priority? Priority, Difficulty? Difficulty,
    UserRef CreatedBy, DateTime CreatedAt);

static class Tasks
{
    // A field that the project has switched off is not sent.
    static readonly Expression<Func<TaskItem, TaskView>> View = t => new(
        t.Id, t.ProjectId, t.Title, t.Description,
        t.AssignedTo == null ? null : new(t.AssignedTo.ArkosUserId, t.AssignedTo.DisplayName),
        t.Project!.EstimateOn ? t.EstimateHours : null,
        t.Project.DeadlineOn ? t.Deadline : null,
        t.Project.PriorityOn ? t.Priority : null,
        t.Project.DifficultyOn ? t.Difficulty : null,
        new(t.CreatedBy!.ArkosUserId, t.CreatedBy.DisplayName), t.CreatedAt);

    public static void MapTasks(this IEndpointRouteBuilder api)
    {
        api.MapPost("/projects/{id:guid}/tasks", async Task<Results<Created<TaskView>, NotFound, ValidationProblem>> (Guid id, NewTask input, ClaimsPrincipal user, ArtexDbContext db, CancellationToken cancel) =>
        {
            if (await db.Projects.SingleOrDefaultAsync(p => p.Id == id, cancel) is not { } project) return TypedResults.NotFound();
            if (await Problems(db, input, project, cancel) is { } problems) return problems;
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
            await db.SaveChangesAsync(cancel);
            return TypedResults.Created($"/tasks/{task.Id}", await Find(db, task.Id, cancel));
        });

        api.MapGet("/tasks/{id:guid}", async Task<Results<Ok<TaskView>, NotFound>> (Guid id, ArtexDbContext db, CancellationToken cancel) =>
            await Find(db, id, cancel) is { } task ? TypedResults.Ok(task) : TypedResults.NotFound());

        api.MapPatch("/tasks/{id:guid}", async Task<Results<Ok<TaskView>, NotFound, ValidationProblem>> (Guid id, TaskEdit input, ArtexDbContext db, CancellationToken cancel) =>
        {
            if (await db.Tasks.Include(t => t.Project).SingleOrDefaultAsync(t => t.Id == id, cancel) is not { } task) return TypedResults.NotFound();
            if (await Problems(db, input, task.Project!, cancel) is { } problems) return problems;
            task.Title = input.Title ?? task.Title;
            Apply(input, task);
            await db.SaveChangesAsync(cancel);
            return TypedResults.Ok(await Find(db, id, cancel));
        });
    }

    static Task<TaskView?> Find(ArtexDbContext db, Guid id, CancellationToken cancel) =>
        db.Tasks.Where(t => t.Id == id).Select(View).SingleOrDefaultAsync(cancel);

    static void Apply(TaskFields input, TaskItem task)
    {
        task.Description = input.Description ?? task.Description;
        if (input.Has(nameof(input.AssignedToId))) task.AssignedToId = input.AssignedToId;
        if (input.Has(nameof(input.EstimateHours))) task.EstimateHours = input.EstimateHours;
        if (input.Has(nameof(input.Deadline))) task.Deadline = input.Deadline;
        if (input.Has(nameof(input.Priority))) task.Priority = input.Priority;
        if (input.Has(nameof(input.Difficulty))) task.Difficulty = input.Difficulty;
    }

    static async Task<ValidationProblem?> Problems(ArtexDbContext db, TaskFields input, Project project, CancellationToken cancel)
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
        if (input.AssignedToId is { } person && !await db.Users.AnyAsync(u => u.ArkosUserId == person, cancel))
        {
            errors[nameof(input.AssignedToId)] = ["There is no such user."];
        }
        return errors.Count == 0 ? null : TypedResults.ValidationProblem(errors);
    }
}
