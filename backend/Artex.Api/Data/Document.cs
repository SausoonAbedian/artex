using Artex.Api.Documents;

namespace Artex.Api.Data;

public class Document
{
    public Guid Id { get; set; }
    public required Guid ProjectId { get; set; }
    public Project? Project { get; set; }
    public required string Name { get; set; }
    public List<DocumentVersion> Versions { get; set; } = [];
}

// One uploaded file. In Blob Storage its name is the ID, never a name the client sent.
public class DocumentVersion
{
    public Guid Id { get; set; }
    public Guid DocumentId { get; set; }
    public Document? Document { get; set; }
    public required int Number { get; set; }
    public required string FileName { get; set; }
    public required DocumentType FileType { get; set; }
    public required Guid UploadedById { get; set; }
    public User? UploadedBy { get; set; }
    public required DateTime UploadedAt { get; set; }
    public List<Job> Jobs { get; set; } = [];
    public DraftBatch? DraftBatch { get; set; }
}
