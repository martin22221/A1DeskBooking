using A1DeskBooking.Web.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace A1DeskBooking.Web.Data;

public class AppDbContext : IdentityDbContext<ApplicationUser>
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Office> Offices => Set<Office>();
    public DbSet<Floor> Floors => Set<Floor>();
    public DbSet<Zone> Zones => Set<Zone>();
    public DbSet<Desk> Desks => Set<Desk>();
    public DbSet<MapFeature> MapFeatures => Set<MapFeature>();
    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    public DbSet<SystemJobState> SystemJobs => Set<SystemJobState>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<ApplicationUser>(e =>
        {
            e.Property(x => x.FullName).HasMaxLength(120);
            e.Property(x => x.Department).HasMaxLength(120);
            e.HasOne(x => x.FavoriteFloor).WithMany().HasForeignKey(x => x.FavoriteFloorId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.FavoriteZone).WithMany().HasForeignKey(x => x.FavoriteZoneId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.FavoriteDesk).WithMany().HasForeignKey(x => x.FavoriteDeskId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<Office>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.ShortName).HasMaxLength(40);
        });

        b.Entity<Floor>(e =>
        {
            e.HasOne(x => x.Office).WithMany(x => x.Floors).HasForeignKey(x => x.OfficeId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.OfficeId, x.Number }).IsUnique();
        });

        b.Entity<Zone>(e =>
        {
            e.HasOne(x => x.Floor).WithMany(x => x.Zones).HasForeignKey(x => x.FloorId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.FloorId, x.Code }).IsUnique();
        });

        b.Entity<MapFeature>(e =>
        {
            e.HasOne(x => x.Zone).WithMany(x => x.Features).HasForeignKey(x => x.ZoneId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Desk>(e =>
        {
            e.HasOne(x => x.Zone).WithMany(x => x.Desks).HasForeignKey(x => x.ZoneId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.ZoneId, x.Number }).IsUnique();
        });

        b.Entity<Booking>(e =>
        {
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Desk).WithMany().HasForeignKey(x => x.DeskId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Ignore(x => x.Code);
            e.Ignore(x => x.IsActive);

            // Ключовата защита срещу двойни резервации – работи и при едновременни заявки,
            // защото се проверява от самата база данни (частични уникални индекси).
            // Резервациите са целодневни, затова "застъпване" = същото бюро на същата дата.
            e.HasIndex(x => new { x.DeskId, x.Date })
                .IsUnique()
                .HasFilter($"\"Status\" <> {(int)BookingStatus.Cancelled}")
                .HasDatabaseName("UX_Booking_ActiveDeskPerDate");
            e.HasIndex(x => new { x.UserId, x.Date })
                .IsUnique()
                .HasFilter($"\"Status\" <> {(int)BookingStatus.Cancelled}")
                .HasDatabaseName("UX_Booking_ActiveUserPerDate");
            e.HasIndex(x => x.RequestToken)
                .IsUnique()
                .HasFilter("\"RequestToken\" IS NOT NULL");
            e.HasIndex(x => new { x.Date, x.Status });
        });

        b.Entity<AuditEntry>(e =>
        {
            e.HasIndex(x => x.TimestampUtc);
            e.Property(x => x.Action).HasMaxLength(120);
            e.Property(x => x.Details).HasMaxLength(2000);
        });

        b.Entity<SystemJobState>(e => e.HasKey(x => x.Key));
    }
}
