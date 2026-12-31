namespace Artex.Api.Data;

// The document line that a task comes from. One task can come from more than one version; a task made by hand has none.
public class TaskSource
{
    public required Guid TaskId { get; init; }
    public TaskItem? Task { get; init; }
    public required Guid DocumentVersionId { get; init; }
    public DocumentVersion? DocumentVersion { get; init; }
    public required int Line { get; init; }
}
