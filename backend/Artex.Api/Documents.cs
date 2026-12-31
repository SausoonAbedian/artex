using System.Linq.Expressions;
using System.Security.Claims;
using Artex.Api.Data;
using Artex.Api.Documents;
using Azure.Storage.Blobs;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

public record DocumentVersionView(Guid Id, int Number, string FileName, DocumentType FileType, UserRef UploadedBy, DateTime UploadedAt, Guid? JobId);

public record DocumentView(Guid Id, string Name, IEnumerable<DocumentVersionView> Versions);

static class DocumentEndpoints
{
    static readonly Expression<Func<Document, DocumentView>> View = d => new(
        d.Id, d.Name,
        d.Versions.OrderByDescending(v => v.Number).Select(v => new DocumentVersionView(
            v.Id, v.Number, v.FileName, v.FileType, new(v.UploadedBy!.ArkosUserId, v.UploadedBy.DisplayName), v.UploadedAt,
            v.Jobs.OrderByDescending(j => j.Id).Select(j => (Guid?)j.Id).FirstOrDefault())));

    public static void MapDocuments(this IEndpointRouteBuilder api)
    {
        api.MapGet("/projects/{id:guid}/documents", async Task<Results<Ok<Page<DocumentView>>, NotFound>> (Guid id, [AsParameters] PageQuery page, ArtexDbContext db, CancellationToken cancel) =>
            await db.Projects.AnyAsync(p => p.Id == id, cancel)
                ? TypedResults.Ok(await db.Documents.Where(d => d.ProjectId == id).OrderByDescending(d => d.Id).Select(View).ToPage(page, cancel))
                : TypedResults.NotFound());

        var uploads = api.MapGroup("")
            // Room for the form around the file; Problem checks the file itself.
            .WithMetadata(new RequestSizeLimitAttribute(DocumentText.MaxFileBytes + 64 * 1024))
            // Safe to switch off: the login is a token in a header, which a browser never sends by itself.
            .DisableAntiforgery();

        uploads.MapPost("/projects/{id:guid}/documents", async Task<Results<Created<DocumentView>, NotFound, ValidationProblem>> (Guid id, IFormFile file, ClaimsPrincipal user, ArtexDbContext db, BlobContainerClient blobs, CancellationToken cancel) =>
        {
            if (!await db.Projects.AnyAsync(p => p.Id == id, cancel)) return TypedResults.NotFound();
            var type = await TypeOf(file, cancel);
            if (Problem(file, type) is { } problem) return problem;
            var version = await Store(file, type!.Value, user, blobs, cancel);
            var document = new Document { ProjectId = id, Name = Path.GetFileNameWithoutExtension(version.FileName), Versions = [version] };
            db.Add(document);
            await db.SaveWithHistory(user.Id(), cancel);
            return await Created(db, document.Id, version.Id, cancel);
        });

        uploads.MapPost("/documents/{id:guid}/versions", async Task<Results<Created<DocumentView>, NotFound, ValidationProblem>> (Guid id, IFormFile file, ClaimsPrincipal user, ArtexDbContext db, BlobContainerClient blobs, CancellationToken cancel) =>
        {
            if (!await db.Documents.AnyAsync(d => d.Id == id, cancel)) return TypedResults.NotFound();
            var type = await TypeOf(file, cancel);
            if (Problem(file, type) is { } problem) return problem;
            var version = await Store(file, type!.Value, user, blobs, cancel);
            await using var transaction = await db.Database.BeginTransactionAsync(cancel);
            // Two uploads at once wait for each other here, so that each gets its own number.
            var document = await db.Documents.FromSql($"""SELECT * FROM "Documents" WHERE "Id" = {id} FOR NO KEY UPDATE""").SingleOrDefaultAsync(cancel);
            if (document is null) return TypedResults.NotFound();
            version.DocumentId = id;
            version.Number = 1 + await db.DocumentVersions.Where(v => v.DocumentId == id).MaxAsync(v => v.Number, cancel);
            db.Add(version);
            await db.SaveWithHistory(user.Id(), cancel);
            await transaction.CommitAsync(cancel);
            return await Created(db, id, version.Id, cancel);
        });

        api.MapGet("/document-versions/{id:guid}/file", async Task<Results<FileStreamHttpResult, NotFound>> (Guid id, ArtexDbContext db, BlobContainerClient blobs, CancellationToken cancel) =>
            await db.DocumentVersions.SingleOrDefaultAsync(v => v.Id == id, cancel) is { } version
                ? TypedResults.File(
                    await Blob(blobs, id).OpenReadAsync(cancellationToken: cancel),
                    version.FileType == DocumentType.Pdf ? "application/pdf" : "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                    version.FileName)
                : TypedResults.NotFound());
    }

    // The file goes first: if saving the row then fails, a file is left that nobody sees, not a row without its file.
    static async Task<DocumentVersion> Store(IFormFile file, DocumentType type, ClaimsPrincipal user, BlobContainerClient blobs, CancellationToken cancel)
    {
        var version = new DocumentVersion
        {
            Id = Guid.CreateVersion7(),
            Number = 1,
            FileName = NameOf(file),
            FileType = type,
            UploadedById = user.Id(),
            UploadedAt = DateTime.UtcNow,
            Jobs = [new() { CreatedById = user.Id(), CreatedAt = DateTime.UtcNow }],
        };
        await using var content = file.OpenReadStream();
        await Blob(blobs, version.Id).UploadAsync(content, cancel);
        return version;
    }

    static async Task<Created<DocumentView>> Created(ArtexDbContext db, Guid id, Guid versionId, CancellationToken cancel) =>
        TypedResults.Created($"/document-versions/{versionId}/file", await db.Documents.Where(d => d.Id == id).Select(View).SingleAsync(cancel));

    public static BlobClient Blob(BlobContainerClient blobs, Guid versionId) => blobs.GetBlobClient(versionId.ToString());

    // Some clients send a whole path. Not Path.GetFileName: on Linux it keeps the folders of a Windows path.
    static string NameOf(IFormFile file) => file.FileName[(file.FileName.LastIndexOfAny(['/', '\\']) + 1)..];

    static ValidationProblem? Problem(IFormFile file, DocumentType? type)
    {
        var problem = file.Length > DocumentText.MaxFileBytes ? $"The file is larger than {DocumentText.MaxFileBytes / 1024 / 1024} MB."
            : type is null ? "Only Word (.docx) and PDF files are accepted, and a Word file must not have a password."
            : NameOf(file).Length > 255 || !new PlainTextAttribute().IsValid(Path.GetFileNameWithoutExtension(NameOf(file))) ? "The file needs a name of at most 255 characters."
            : null;
        return problem is null ? null : TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["file"] = [problem] });
    }

    // shortcut: any zip file named .docx passes; DocumentText finds that out when it reads the text.
    static async Task<DocumentType?> TypeOf(IFormFile file, CancellationToken cancel)
    {
        var start = new byte[1024];
        await using var content = file.OpenReadStream();
        await content.ReadAtLeastAsync(start, start.Length, throwOnEndOfStream: false, cancel);
        return Path.GetExtension(NameOf(file)).ToLowerInvariant() switch
        {
            ".docx" when start.AsSpan().StartsWith("PK\u0003\u0004"u8) => DocumentType.Docx,
            // PDF readers allow other bytes before the header.
            ".pdf" when start.AsSpan().IndexOf("%PDF-"u8) >= 0 => DocumentType.Pdf,
            _ => null,
        };
    }
}
