using System.Text.Json.Serialization;

namespace Artex.Api.Data;

// Saved as numbers: add a new value only at the end.
[JsonConverter(typeof(JsonStringEnumConverter<MatchCertainty>))]
public enum MatchCertainty { SameTask, MaybeRelated }

[JsonConverter(typeof(JsonStringEnumConverter<DuplicateChoice>))]
public enum DuplicateChoice { UseExistingTask, KeepBoth, DropDraft }

// What the AI drafted from one uploaded file. Drafts are no tasks until a person approves the batch.
public class DraftBatch
{
    public Guid Id { get; set; }
    public required Guid ProjectId { get; set; }
    public Project? Project { get; set; }
    public required Guid DocumentVersionId { get; set; }
    public DocumentVersion? DocumentVersion { get; set; }
    public required DateTime CreatedAt { get; set; }
    // False while the check is still to come, and when it failed: then a draft without a mark says nothing.
    public bool DuplicatesChecked { get; set; }
    // Both are empty while the batch is in review. After that, its drafts never change again.
    public Guid? ApprovedById { get; set; }
    public User? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public List<DraftTask> Tasks { get; set; } = [];
}

public class DraftTask
{
    public Guid Id { get; set; }
    public Guid BatchId { get; set; }
    public DraftBatch? Batch { get; set; }
    public Guid? ParentId { get; set; }
    public DraftTask? Parent { get; set; }
    public required string Title { get; set; }
    public required string Description { get; set; }
    // Empty for a draft that a person added.
    public int? SourceLine { get; set; }
    public DateTime? DeletedAt { get; set; }

    // Only the ones that the project had on.
    public decimal? EstimateHours { get; set; }
    public DateOnly? Deadline { get; set; }
    public Priority? Priority { get; set; }
    public Difficulty? Difficulty { get; set; }

    // The duplicate check sets all three or none.
    public Guid? LooksLikeTaskId { get; set; }
    public TaskItem? LooksLikeTask { get; set; }
    public MatchCertainty? MatchCertainty { get; set; }
    public string? MatchReason { get; set; }
    // What a person decided about the mark. It happens when the batch is approved.
    public DuplicateChoice? DuplicateChoice { get; set; }

    public List<DraftLink> Links { get; set; } = [];
}

// The same as TaskLink, between two drafts of one batch.
public class DraftLink
{
    public Guid Id { get; set; }
    public Guid FromDraftId { get; set; }
    public DraftTask? FromDraft { get; set; }
    public Guid ToDraftId { get; set; }
    public DraftTask? ToDraft { get; set; }
    public required LinkType Type { get; set; }
}
