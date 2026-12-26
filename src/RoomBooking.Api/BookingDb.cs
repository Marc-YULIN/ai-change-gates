using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace RoomBooking;

public sealed record Building(int Id, string Name, string TimeZoneId);
public sealed record Room(int Id, int BuildingId, string Name);
public sealed record BuildingAdmin(int BuildingId, string UserId);

public sealed class Booking
{
    public int Id { get; set; }
    public int RoomId { get; set; }
    public required string OwnerId { get; set; }
    public required string Title { get; set; }
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    public string Status { get; set; } = "active";
    public DateTime CreatedUtc { get; set; }
}

public sealed class AuditEntry
{
    public int Id { get; set; }
    public int BookingId { get; set; }
    public required string ActorId { get; set; }
    public required string Action { get; set; }
    public required string Outcome { get; set; }
    public DateTime AtUtc { get; set; }
}

public sealed partial class BookingDb(DbContextOptions<BookingDb> options) : DbContext(options)
{
    public DbSet<Building> Buildings => Set<Building>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<BuildingAdmin> BuildingAdmins => Set<BuildingAdmin>();
    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcTime>();
    }

    // SQLite does not preserve the kind when materializing timestamps.
    private sealed class UtcTime() : ValueConverter<DateTime, DateTime>(
        value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Building>().HasData(
            new Building(1, "North", "Asia/Taipei"),
            new Building(2, "West", "Europe/London"));
        modelBuilder.Entity<Room>().HasData(
            new Room(1, 1, "Fern"), new Room(2, 1, "Oak"),
            new Room(3, 2, "Lily"), new Room(4, 2, "Maple"));
        modelBuilder.Entity<Room>().HasOne<Building>().WithMany().HasForeignKey(r => r.BuildingId);
        modelBuilder.Entity<BuildingAdmin>().HasKey(a => new { a.BuildingId, a.UserId });
        modelBuilder.Entity<BuildingAdmin>().HasOne<Building>().WithMany().HasForeignKey(a => a.BuildingId);
        modelBuilder.Entity<BuildingAdmin>().HasData(
            new BuildingAdmin(1, "north-admin"), new BuildingAdmin(2, "west-admin"));
        modelBuilder.Entity<Booking>().HasOne<Room>().WithMany().HasForeignKey(b => b.RoomId);
        modelBuilder.Entity<Booking>().HasIndex(b => new { b.RoomId, b.StartUtc });
        modelBuilder.Entity<AuditEntry>().HasOne<Booking>().WithMany().HasForeignKey(a => a.BookingId);
        ConfigureFeature(modelBuilder);
    }

    static partial void ConfigureFeature(ModelBuilder modelBuilder);

    public IQueryable<Booking> ActiveBetween(DateTime from, DateTime to) =>
        Bookings.Where(b => b.Status == "active" && b.StartUtc < to && from < b.EndUtc);

    public Task<bool> IsAdminAsync(int roomId, string actor, CancellationToken ct) =>
        BuildingAdmins.AnyAsync(a => a.UserId == actor &&
            Rooms.Any(r => r.Id == roomId && r.BuildingId == a.BuildingId), ct);

    public async Task<Booking?> VisibleAsync(int id, string actor, CancellationToken ct)
    {
        var booking = await Bookings.FindAsync([id], ct);
        if (booking == null || booking.OwnerId == actor)
        {
            return booking;
        }

        return await IsAdminAsync(booking.RoomId, actor, ct) ? booking : null;
    }
}
