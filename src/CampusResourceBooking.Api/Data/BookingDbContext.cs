using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace CampusResourceBooking.Api.Data;

public sealed class BookingDbContext(DbContextOptions<BookingDbContext> options) : IdentityDbContext<IdentityUser>(options)
{
    public DbSet<ResourceCategory> ResourceCategories => Set<ResourceCategory>();
    public DbSet<Resource> Resources => Set<Resource>();
    public DbSet<Booking> Bookings => Set<Booking>();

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

        var resources = modelBuilder.Entity<Resource>();
        resources.Property(resource => resource.Name).HasMaxLength(100);
        resources.Property(resource => resource.Description).HasMaxLength(500);
        // Require the retirement state read by EF Core to still match when a resource is updated.
        resources.Property(resource => resource.IsRetired).IsConcurrencyToken();
        resources.HasOne(resource => resource.Category).WithMany()
            .HasForeignKey(resource => resource.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        // The migration inserts these rows once. Running --initialize again keeps
        // existing rows, admin edits, and retirement status unchanged.
        resources.HasData(
            new Resource { Id = 1, Name = "Classroom A-101", CategoryId = 1, Description = "Seats 30 with a whiteboard and a ceiling projector." },
            new Resource { Id = 2, Name = "Classroom A-102", CategoryId = 1, Description = "Seats 30 with a whiteboard." },
            new Resource { Id = 3, Name = "Classroom A-201", CategoryId = 1, Description = "Seats 40 in tiered rows." },
            new Resource { Id = 4, Name = "Classroom A-202", CategoryId = 1, Description = "Seats 40 with movable tables." },
            new Resource { Id = 5, Name = "Classroom B-101", CategoryId = 1, Description = "Seats 25 with a smart board." },
            new Resource { Id = 6, Name = "Classroom B-102", CategoryId = 1, Description = "Seats 25 with a smart board." },
            new Resource { Id = 7, Name = "Classroom B-201", CategoryId = 1, Description = "Seats 50 with a lecture podium." },
            new Resource { Id = 8, Name = "Classroom B-202", CategoryId = 1, Description = "Seats 50 with a lecture podium." },
            new Resource { Id = 9, Name = "Study Room 1", CategoryId = 2, Description = "Seats four." },
            new Resource { Id = 10, Name = "Study Room 2", CategoryId = 2, Description = "Seats four." },
            new Resource { Id = 11, Name = "Study Room 3", CategoryId = 2, Description = "Seats six with a wall screen." },
            new Resource { Id = 12, Name = "Study Room 4", CategoryId = 2, Description = "Seats eight with a wall screen." },
            new Resource { Id = 13, Name = "Computer Lab C-110", CategoryId = 3, Description = "24 Windows workstations." },
            new Resource { Id = 14, Name = "Network Lab C-120", CategoryId = 3, Description = "16 workstations with switching and routing equipment." },
            new Resource { Id = 15, Name = "Projector P-01", CategoryId = 4, Description = "Portable HD projector with HDMI." },
            new Resource { Id = 16, Name = "Projector P-02", CategoryId = 4, Description = "Portable HD projector with HDMI." },
            new Resource { Id = 17, Name = "Projector P-03", CategoryId = 4, Description = "Portable 4K projector with HDMI and USB-C." },
            new Resource { Id = 18, Name = "Projector P-04", CategoryId = 4, Description = "Short-throw projector for small rooms." },
            new Resource { Id = 19, Name = "Audiovisual Kit AV-01", CategoryId = 5, Description = "Camera, tripod, and wireless microphone." },
            new Resource { Id = 20, Name = "Audiovisual Kit AV-02", CategoryId = 5, Description = "Portable speaker, mixer, and two microphones." });
        var bookings = modelBuilder.Entity<Booking>();
        bookings.Property(booking => booking.Status).HasConversion<string>().HasMaxLength(16);
        bookings.HasOne(booking => booking.Resource).WithMany()
            .HasForeignKey(booking => booking.ResourceId)
            .OnDelete(DeleteBehavior.Restrict);
        bookings.HasOne(booking => booking.Owner).WithMany()
            .HasForeignKey(booking => booking.OwnerId)
            .OnDelete(DeleteBehavior.Restrict);
        bookings.HasIndex(booking => new { booking.OwnerId, booking.StartUtc });
        bookings.HasIndex(booking => new { booking.ResourceId, booking.Status, booking.StartUtc });
    }
}
