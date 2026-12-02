using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace CampusResourceBooking.Api.Data;

public sealed class BookingDbContext(DbContextOptions<BookingDbContext> options) : IdentityDbContext<IdentityUser>(options)
{
    public DbSet<ResourceCategory> ResourceCategories => Set<ResourceCategory>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        var categories = modelBuilder.Entity<ResourceCategory>();
        categories.Property(category => category.Name).HasMaxLength(64);
        categories.HasIndex(category => category.Name).IsUnique();
        categories.HasData(
            new ResourceCategory { Id = 1, Name = "Classroom" },
            new ResourceCategory { Id = 2, Name = "Study room" },
            new ResourceCategory { Id = 3, Name = "Lab" },
            new ResourceCategory { Id = 4, Name = "Projector" },
            new ResourceCategory { Id = 5, Name = "Audiovisual kit" });
    }
}
