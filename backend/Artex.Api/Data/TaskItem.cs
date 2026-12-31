using System.Text.Json.Serialization;

namespace Artex.Api.Data;

// Saved as numbers, so that they sort: add a new value only at the end.
[JsonConverter(typeof(JsonStringEnumConverter<Priority>))]
public enum Priority { Low, Medium, High }

[JsonConverter(typeof(JsonStringEnumConverter<Difficulty>))]
public enum Difficulty { Easy, Medium, Hard }

public class TaskItem
{
    public Guid Id { get; set; }
    public required Guid ProjectId { get; set; }
    public Project? Project { get; set; }
    public Guid? ParentId { get; set; }
    public TaskItem? Parent { get; set; }
    public required string Title { get; set; }
    public required string Description { get; set; }
    public Guid? AssignedToId { get; set; }
    public User? AssignedTo { get; set; }

    // Optional fields: they stay here when the project switches them off.
    public decimal? EstimateHours { get; set; }
    public DateOnly? Deadline { get; set; }
    public Priority? Priority { get; set; }
    public Difficulty? Difficulty { get; set; }

    public required Guid CreatedById { get; set; }
    public User? CreatedBy { get; set; }
    public required DateTime CreatedAt { get; set; }
}
