using System.Text.Json.Serialization;

namespace Artex.Api.Data;

// Saved as numbers, so that they sort: add a new value only at the end.
[JsonConverter(typeof(JsonStringEnumConverter<Priority>))]
public enum Priority { Low, Medium, High }

[JsonConverter(typeof(JsonStringEnumConverter<Difficulty>))]
public enum Difficulty { Easy, Medium, Hard }

[JsonConverter(typeof(JsonStringEnumConverter<TaskItemStatus>))]
public enum TaskItemStatus { New, InProgress, Closed, Obsolete, Cancelled }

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

    public TaskItemStatus Status { get; set; }
    // Set exactly while the status is Cancelled.
    public string? CancelReason { get; set; }
    // A person checked the whole result of this parent task.
    public bool Accepted { get; set; }
    // Both are set on superseded work, which is always closed.
    public string? SupersededReason { get; set; }
    public Guid? SupersededById { get; set; }
    public TaskItem? SupersededBy { get; set; }

    // Optional fields: they stay here when the project switches them off.
    public decimal? EstimateHours { get; set; }
    public DateOnly? Deadline { get; set; }
    public Priority? Priority { get; set; }
    public Difficulty? Difficulty { get; set; }

    public required Guid CreatedById { get; set; }
    public User? CreatedBy { get; set; }
    public required DateTime CreatedAt { get; set; }
}
