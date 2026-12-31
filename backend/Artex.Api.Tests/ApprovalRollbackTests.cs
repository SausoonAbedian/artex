using Artex.Api.Data;
using Artex.Api.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Artex.Api.Tests;

[Collection("database")]
public class ApprovalRollbackTests(ArtexApp app)
{
    // Without the approval columns a batch looks unapproved, so approving it again would make its tasks a second time.
    [Fact]
    public async Task Approval_cannot_be_rolled_back_once_a_batch_is_approved()
    {
        var connection = "";
        await app.Query(db => Task.FromResult(connection = db.Database.GetConnectionString()!));
        // Its own database: the other tests keep theirs.
        var options = new DbContextOptionsBuilder<ArtexDbContext>()
            .UseNpgsql(new NpgsqlConnectionStringBuilder(connection) { Database = "rollback" }.ConnectionString).Options;
        await using var db = new ArtexDbContext(options);
        await db.Database.MigrateAsync();
        const string beforeApproval = "20261231080603_AddRedo";
        var migrator = db.GetService<IMigrator>();

        // With nothing approved it rolls back as before.
        await migrator.MigrateAsync(beforeApproval);
        await migrator.MigrateAsync();

        var user = new User { ArkosUserId = Guid.NewGuid(), DisplayName = "Ani" };
        var project = new Project { Name = "Shop", CreatedById = user.ArkosUserId, CreatedAt = DateTime.UtcNow };
        var version = new DocumentVersion { Number = 1, FileName = "a.docx", FileType = DocumentType.Docx, UploadedById = user.ArkosUserId, UploadedAt = DateTime.UtcNow };
        db.Add(user);
        db.Add(project);
        await db.SaveChangesAsync();
        db.Add(new Document { ProjectId = project.Id, Name = "a", Versions = [version] });
        await db.SaveChangesAsync();
        db.Add(new DraftBatch { ProjectId = project.Id, DocumentVersionId = version.Id, CreatedAt = DateTime.UtcNow, ApprovedById = user.ArkosUserId, ApprovedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        var refused = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(beforeApproval));

        Assert.Contains("approved", refused.MessageText);
        db.ChangeTracker.Clear();
        Assert.NotNull((await db.DraftBatches.SingleAsync()).ApprovedAt);
    }
}
