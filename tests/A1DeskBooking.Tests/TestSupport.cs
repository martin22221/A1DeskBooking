using A1DeskBooking.Web.Data;
using A1DeskBooking.Web.Models;
using A1DeskBooking.Web.Services;
using Microsoft.EntityFrameworkCore;

namespace A1DeskBooking.Tests;

public sealed class FakeClock : IClock
{
    public DateTime UtcNow { get; set; } = DateTime.UtcNow;

    /// <summary>Задава часовника по местно време в София.</summary>
    public void SetSofia(DateOnly date, int hour, int minute = 0) =>
        UtcNow = SofiaTime.ToUtc(date, new TimeOnly(hour, minute));
}

/// <summary>Отделна SQLite база (файл) за всеки тест – с реалните миграции и уникални индекси.</summary>
public sealed class TestDb : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"a1test_{Guid.NewGuid():N}.db");
    public FakeClock Clock { get; } = new();
    public DateOnly Monday { get; }
    public int DeskA { get; private set; }
    public int DeskB { get; private set; }
    public int DeskBroken { get; private set; }
    public const string Alice = "u-alice";
    public const string Bob = "u-bob";

    public TestDb()
    {
        // Работен понеделник в бъдещето спрямо реалната дата
        var d = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7);
        while (d.DayOfWeek != DayOfWeek.Monday) d = d.AddDays(1);
        Monday = d;
        Clock.SetSofia(Monday.AddDays(-3), 12); // петък, 12:00

        using var db = NewContext();
        db.Database.Migrate();
        var office = new Office { Name = "Тест офис", ShortName = "Тест", City = "София", Address = "ул. Тест 1" };
        var floor = new Floor { Office = office, Number = 3, Name = "Етаж 3" };
        var zone = new Zone { Floor = floor, Code = "3A", Name = "Зона А" };
        var a = new Desk { Zone = zone, Number = "301", Row = 1, Col = 1, HasMonitor = true };
        var b = new Desk { Zone = zone, Number = "302", Row = 1, Col = 2 };
        var broken = new Desk { Zone = zone, Number = "303", Row = 1, Col = 3, IsAvailable = false, UnavailableReason = "ремонт" };
        db.AddRange(office, floor, zone, a, b, broken);
        db.Users.AddRange(
            new ApplicationUser { Id = Alice, UserName = "alice@t.test", Email = "alice@t.test", FullName = "Алиса", Status = UserStatus.Active },
            new ApplicationUser { Id = Bob, UserName = "bob@t.test", Email = "bob@t.test", FullName = "Боб", Status = UserStatus.Active });
        db.SaveChanges();
        DeskA = a.Id; DeskB = b.Id; DeskBroken = broken.Id;
    }

    public AppDbContext NewContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={Path};Default Timeout=30;Pooling=False").Options);

    public (BookingService Svc, AppDbContext Db) Service()
    {
        var db = NewContext();
        return (new BookingService(db, new SofiaTime(Clock), new AuditService(db, Clock)), db);
    }

    public void Dispose()
    {
        foreach (var f in new[] { Path, Path + "-wal", Path + "-shm" })
            try { File.Delete(f); } catch { /* временен файл */ }
    }
}
