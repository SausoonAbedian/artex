using Microsoft.EntityFrameworkCore;

namespace Artex.Api.Data;

public class ArtexDbContext(DbContextOptions<ArtexDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Arkos makes this ID, so the database context must never make one up.
        modelBuilder.Entity<User>().HasKey(u => u.ArkosUserId);
        modelBuilder.Entity<User>().Property(u => u.ArkosUserId).ValueGeneratedNever();
    }
}
