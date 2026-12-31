using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Artex.Api.Data;

public class ArtexDbContext(DbContextOptions<ArtexDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<TaskItem> Tasks => Set<TaskItem>();
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<DocumentVersion> DocumentVersions => Set<DocumentVersion>();
    public DbSet<Job> AiJobs => Set<Job>();
    public DbSet<DraftBatch> DraftBatches => Set<DraftBatch>();
    public DbSet<DraftTask> DraftTasks => Set<DraftTask>();
    public DbSet<DraftLink> DraftLinks => Set<DraftLink>();
    public DbSet<TaskLink> TaskLinks => Set<TaskLink>();
    public DbSet<TaskSource> TaskSources => Set<TaskSource>();
    public DbSet<TimeEntry> TimeEntries => Set<TimeEntry>();
    public DbSet<HistoryRow> History => Set<HistoryRow>();
    public DbSet<AiModel> AiModels => Set<AiModel>();
    public DbSet<AiSetting> AiSettings => Set<AiSetting>();

    // Saves the changes together with their history rows, so there is never one without the other.
    public async Task SaveWithHistory(Guid userId, CancellationToken cancel)
    {
        var time = DateTime.UtcNow;
        foreach (var entry in ChangeTracker.Entries().ToList())
        {
            var itemType = entry.Entity switch { Project => "project", TaskItem => "task", TimeEntry => "time entry", Document => "document", DocumentVersion => "document version", DraftBatch => "draft batch", DraftTask draft when !IsFromAi(draft, entry.State) => "draft", Job => "AI job", _ => null };
            if (itemType is null || entry.State is not (EntityState.Added or EntityState.Modified)) continue;
            var isNew = entry.State == EntityState.Added;
            // One edit can also move the task: that makes two rows.
            foreach (var change in entry.Properties.Where(p => isNew ? p.CurrentValue is not null : p.IsModified).GroupBy(p => isNew ? "created" : ActionOf(p)))
            {
                History.Add(new()
                {
                    UserId = userId,
                    Time = time,
                    ItemType = itemType,
                    ItemId = (Guid)entry.Property("Id").CurrentValue!,
                    Action = change.Key,
                    OldValue = isNew ? null : ToJson(change, p => p.OriginalValue),
                    NewValue = ToJson(change, p => p.CurrentValue),
                });
            }
        }
        foreach (var entry in ChangeTracker.Entries<TaskLink>().Where(e => e.State is EntityState.Added or EntityState.Deleted).ToList())
        {
            var (link, added) = (entry.Entity, entry.State == EntityState.Added);
            // Both tasks show the link, so both get a row.
            foreach (var (taskId, otherId) in new[] { (link.FromTaskId, link.ToTaskId), (link.ToTaskId, link.FromTaskId) })
            {
                var field = JsonNamingPolicy.CamelCase.ConvertName(link.SideOf(taskId).ToString());
                History.Add(new()
                {
                    UserId = userId,
                    Time = time,
                    ItemType = "task",
                    ItemId = taskId,
                    Action = added ? "linked" : "unlinked",
                    OldValue = JsonSerializer.SerializeToElement(new Dictionary<string, Guid?> { [field] = added ? null : otherId }),
                    NewValue = JsonSerializer.SerializeToElement(new Dictionary<string, Guid?> { [field] = added ? otherId : null }),
                });
            }
        }
        foreach (var source in ChangeTracker.Entries<TaskSource>().Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToList())
        {
            History.Add(new()
            {
                UserId = userId,
                Time = time,
                ItemType = "task",
                ItemId = source.TaskId,
                Action = "source added",
                NewValue = JsonSerializer.SerializeToElement(new { documentVersionId = source.DocumentVersionId, line = source.Line }),
            });
        }
        await SaveChangesAsync(cancel);
    }

    // The row of the batch, or of the job that redid a part, covers the drafts that the AI made. After that, each change has its own row.
    static bool IsFromAi(DraftTask draft, EntityState state) => state == EntityState.Added && draft.SourceLine is not null;

    static string ActionOf(PropertyEntry property) => property.Metadata.Name switch
    {
        // "Try again" is all that a person can change on a job.
        _ when property.EntityEntry.Entity is Job => "retried",
        nameof(TaskItem.ParentId) => "moved",
        nameof(DraftBatch.ApprovedById) or nameof(DraftBatch.ApprovedAt) => "approved",
        nameof(Project.DeletedAt) => "deleted",
        nameof(TaskItem.Accepted) when property.CurrentValue is true => "accepted",
        nameof(TaskItem.SupersededReason) or nameof(TaskItem.SupersededById) when property.CurrentValue is not null => "superseded",
        // A new status can also take away the reason and the marks: that belongs to the same row.
        nameof(TaskItem.Status) or nameof(TaskItem.CancelReason) or nameof(TaskItem.Accepted) or nameof(TaskItem.SupersededReason) or nameof(TaskItem.SupersededById) =>
            property.EntityEntry.Entity is TaskItem { Status: TaskItemStatus.Cancelled } ? "cancelled" : "status changed",
        _ => "edited",
    };

    static JsonElement ToJson(IEnumerable<PropertyEntry> properties, Func<PropertyEntry, object?> value) =>
        JsonSerializer.SerializeToElement(properties.ToDictionary(p => JsonNamingPolicy.CamelCase.ConvertName(p.Metadata.Name), value));

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Arkos makes this ID, so the database context must never make one up.
        modelBuilder.Entity<User>().HasKey(u => u.ArkosUserId);
        modelBuilder.Entity<User>().Property(u => u.ArkosUserId).ValueGeneratedNever();

        // A deleted project is only hidden.
        modelBuilder.Entity<Project>().HasQueryFilter(p => p.DeletedAt == null);
        modelBuilder.Entity<TaskItem>().HasQueryFilter(t => t.Project!.DeletedAt == null);
        modelBuilder.Entity<Project>().HasOne(p => p.CreatedBy).WithMany().OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<TaskItem>().HasOne(t => t.Project).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<TaskItem>().HasOne(t => t.Parent).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<TaskItem>().HasOne(t => t.SupersededBy).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<TaskItem>().HasOne(t => t.AssignedTo).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<TaskItem>().HasOne(t => t.CreatedBy).WithMany().OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Document>().HasQueryFilter(d => d.Project!.DeletedAt == null);
        modelBuilder.Entity<DocumentVersion>().HasQueryFilter(v => v.Document!.Project!.DeletedAt == null);
        modelBuilder.Entity<Document>().HasOne(d => d.Project).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<DocumentVersion>().HasOne(v => v.Document).WithMany(d => d.Versions).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<DocumentVersion>().HasOne(v => v.UploadedBy).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<DocumentVersion>().HasIndex(v => new { v.DocumentId, v.Number }).IsUnique();

        modelBuilder.Entity<Job>().HasQueryFilter(j => j.DocumentVersion!.Document!.Project!.DeletedAt == null);
        modelBuilder.Entity<Job>().HasOne(j => j.DocumentVersion).WithMany(v => v.Jobs).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Job>().HasOne(j => j.CreatedBy).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Job>().HasIndex(j => j.Status);
        modelBuilder.Entity<Job>().HasOne<DraftTask>().WithMany().HasForeignKey(j => j.DraftId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Job>().HasIndex(j => j.DocumentVersionId);
        // One job at a time works on the drafts of a file, so two never change them at once and a double click never pays twice.
        modelBuilder.Entity<Job>().HasIndex(j => j.DocumentVersionId, "IX_AiJobs_OneAtATime").IsUnique()
            .HasFilter($"\"Status\" IN ({(int)JobStatus.Waiting}, {(int)JobStatus.Running})");

        // A removed draft is only hidden.
        modelBuilder.Entity<DraftBatch>().HasQueryFilter(b => b.Project!.DeletedAt == null);
        modelBuilder.Entity<DraftTask>().HasQueryFilter(t => t.DeletedAt == null && t.Batch!.Project!.DeletedAt == null);
        modelBuilder.Entity<DraftLink>().HasQueryFilter(l => l.FromDraft!.DeletedAt == null && l.ToDraft!.DeletedAt == null && l.FromDraft.Batch!.Project!.DeletedAt == null);
        modelBuilder.Entity<DraftBatch>().HasOne(b => b.Project).WithMany().OnDelete(DeleteBehavior.Restrict);
        // One to one, so the database refuses a second batch for the same file.
        modelBuilder.Entity<DraftBatch>().HasOne(b => b.DocumentVersion).WithOne(v => v.DraftBatch).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<DraftBatch>().HasOne(b => b.ApprovedBy).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<DraftTask>().HasOne(t => t.Batch).WithMany(b => b.Tasks).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<DraftTask>().HasOne(t => t.Parent).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<DraftTask>().HasOne(t => t.LooksLikeTask).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<DraftLink>().HasOne(l => l.FromDraft).WithMany(t => t.Links).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<DraftLink>().HasOne(l => l.ToDraft).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<DraftLink>().HasIndex(l => new { l.FromDraftId, l.ToDraftId, l.Type }).IsUnique();

        modelBuilder.Entity<TaskLink>().HasQueryFilter(l => l.FromTask!.Project!.DeletedAt == null);
        modelBuilder.Entity<TaskLink>().HasOne(l => l.FromTask).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<TaskLink>().HasOne(l => l.ToTask).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<TaskLink>().HasIndex(l => new { l.FromTaskId, l.ToTaskId, l.Type }).IsUnique();

        modelBuilder.Entity<TaskSource>().HasKey(s => new { s.TaskId, s.DocumentVersionId, s.Line });
        modelBuilder.Entity<TaskSource>().HasQueryFilter(s => s.Task!.Project!.DeletedAt == null);
        modelBuilder.Entity<TaskSource>().HasOne(s => s.Task).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<TaskSource>().HasOne(s => s.DocumentVersion).WithMany().OnDelete(DeleteBehavior.Restrict);

        // A removed entry is only hidden.
        modelBuilder.Entity<TimeEntry>().HasQueryFilter(e => e.DeletedAt == null && e.Task!.Project!.DeletedAt == null);
        modelBuilder.Entity<TimeEntry>().Property(e => e.Hours).HasPrecision(4, 2);
        modelBuilder.Entity<TimeEntry>().HasOne(e => e.Task).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<TimeEntry>().HasOne(e => e.User).WithMany().OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<HistoryRow>().HasOne(h => h.User).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<HistoryRow>().HasIndex(h => new { h.ItemId, h.Time });

        var haiku = new AiModel { Id = new("019b7281-6c00-7a51-9c1e-5d0b6f3a2e01"), Name = "claude-haiku-5-5" };
        var sonnet = new AiModel { Id = new("019b7281-6c00-7a51-9c1e-5d0b6f3a2e02"), Name = "claude-sonnet-5-6" };
        modelBuilder.Entity<AiModel>().HasIndex(m => m.Name).IsUnique();
        modelBuilder.Entity<AiModel>().HasData(haiku, sonnet);

        modelBuilder.Entity<AiSetting>().HasKey(s => s.Job);
        modelBuilder.Entity<AiSetting>().Property(s => s.Job).HasConversion<string>();
        // Restrict, not the default cascade: deleting a model must never delete a job's setting.
        modelBuilder.Entity<AiSetting>().HasOne<AiModel>().WithMany().HasForeignKey(s => s.ModelId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<AiSetting>().HasData(
            new AiSetting { Job = AiJob.RequirementsCheck, ModelId = haiku.Id },
            new AiSetting { Job = AiJob.Drafting, ModelId = sonnet.Id });
    }
}
