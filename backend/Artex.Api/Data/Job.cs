using System.Text.Json.Serialization;

namespace Artex.Api.Data;

// Saved as numbers: add a new value only at the end.
[JsonConverter(typeof(JsonStringEnumConverter<JobStatus>))]
public enum JobStatus { Waiting, Running, Done, Failed }

// The AI work on one uploaded file, or on a part of its drafts. The table is also the queue; only JobQueue may know that.
public class Job
{
    public Guid Id { get; set; }
    public Guid DocumentVersionId { get; set; }
    public DocumentVersion? DocumentVersion { get; set; }
    // Only for a redo: the top of the part of the draft tree to redo, and what the person wants changed.
    public Guid? DraftId { get; set; }
    public string? Note { get; set; }
    // The redone part is saved. Kept, so that another try does not pay for it again.
    public bool IsRedone { get; set; }
    public JobStatus Status { get; set; }
    // For the user to read, so it never quotes the document or the AI.
    public string? Error { get; set; }
    public int Tries { get; set; }
    // Set while a job waits for its next try.
    public DateTime? NextTryAt { get; set; }
    // The answer of the requirements check. Kept, so that another try does not pay for it again.
    public bool? HasRequirements { get; set; }
    public required Guid CreatedById { get; set; }
    public User? CreatedBy { get; set; }
    public required DateTime CreatedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
}
