namespace Artex.Api.Data;

// What the AI drafted from one uploaded file. Drafts are no tasks until a person approves the batch.
public class DraftBatch
{
    public Guid Id { get; set; }
    public required Guid ProjectId { get; set; }
    public Project? Project { get; set; }
    public required Guid DocumentVersionId { get; set; }
    public DocumentVersion? DocumentVersion { get; set; }
    public required DateTime CreatedAt { get; set; }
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
    public required int SourceLine { get; set; }

    // Only the ones that the project had on.
    public decimal? EstimateHours { get; set; }
    public DateOnly? Deadline { get; set; }
    public Priority? Priority { get; set; }
    public Difficulty? Difficulty { get; set; }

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
