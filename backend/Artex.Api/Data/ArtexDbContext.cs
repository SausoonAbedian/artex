using Microsoft.EntityFrameworkCore;

namespace Artex.Api.Data;

public class ArtexDbContext(DbContextOptions<ArtexDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Project> Projects => Set<Project>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Arkos makes this ID, so the database context must never make one up.
        modelBuilder.Entity<User>().HasKey(u => u.ArkosUserId);
        modelBuilder.Entity<User>().Property(u => u.ArkosUserId).ValueGeneratedNever();

        // A deleted project is only hidden.
        modelBuilder.Entity<Project>().HasQueryFilter(p => p.DeletedAt == null);
        modelBuilder.Entity<Project>().HasOne(p => p.CreatedBy).WithMany().OnDelete(DeleteBehavior.Restrict);
    }
}
