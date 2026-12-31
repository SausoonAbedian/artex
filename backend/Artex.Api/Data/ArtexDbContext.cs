using Microsoft.EntityFrameworkCore;

namespace Artex.Api.Data;

public class ArtexDbContext(DbContextOptions<ArtexDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<TaskItem> Tasks => Set<TaskItem>();
    public DbSet<AiModel> AiModels => Set<AiModel>();
    public DbSet<AiSetting> AiSettings => Set<AiSetting>();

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
        modelBuilder.Entity<TaskItem>().HasOne(t => t.AssignedTo).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<TaskItem>().HasOne(t => t.CreatedBy).WithMany().OnDelete(DeleteBehavior.Restrict);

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
