using Microsoft.AspNetCore.Identity;

namespace A1DeskBooking.Web.Models;

public enum UserStatus
{
    Pending = 0,
    Active = 1,
    Blocked = 2,
    Rejected = 3
}

public class ApplicationUser : IdentityUser
{
    public string FullName { get; set; } = "";
    public string Department { get; set; } = "";
    public UserStatus Status { get; set; } = UserStatus.Pending;
    public DateTime CreatedAtUtc { get; set; }

    // Настройки за известия (само предпочитания – изпращането зависи от SMTP настройка)
    public bool NotifyEmail { get; set; } = true;
    public bool NotifyReminder { get; set; } = true;
    public bool NotifyWeeklyReport { get; set; }
    public bool NotifyChanges { get; set; } = true;

    // Предпочитани места
    public int? FavoriteFloorId { get; set; }
    public Floor? FavoriteFloor { get; set; }
    public int? FavoriteZoneId { get; set; }
    public Zone? FavoriteZone { get; set; }
    public int? FavoriteDeskId { get; set; }
    public Desk? FavoriteDesk { get; set; }
}

public class Office
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string ShortName { get; set; } = "";
    public string City { get; set; } = "";
    public string Address { get; set; } = "";
    public TimeOnly WorkdayStart { get; set; } = new(9, 0);
    public TimeOnly WorkdayEnd { get; set; } = new(18, 0);
    public bool OpenOnWeekends { get; set; }
    public bool IsActive { get; set; } = true;
    public List<Floor> Floors { get; set; } = new();
}

public class Floor
{
    public int Id { get; set; }
    public int OfficeId { get; set; }
    public Office Office { get; set; } = null!;
    public int Number { get; set; }
    public string Name { get; set; } = "";
    public List<Zone> Zones { get; set; } = new();
}

public class Zone
{
    public int Id { get; set; }
    public int FloorId { get; set; }
    public Floor Floor { get; set; } = null!;
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public int GridColumns { get; set; } = 5;
    public int GridRows { get; set; } = 4;
    public List<Desk> Desks { get; set; } = new();
    public List<MapFeature> Features { get; set; } = new();
}

public enum MapFeatureType
{
    ConferenceRoom = 0,
    Column = 1,
    Kitchen = 2,
    Printer = 3,
    Storage = 4
}

/// <summary>Нерезервируем елемент от схемата: зала, колона, кухня и др.</summary>
public class MapFeature
{
    public int Id { get; set; }
    public int ZoneId { get; set; }
    public Zone Zone { get; set; } = null!;
    public MapFeatureType Type { get; set; }
    public string Label { get; set; } = "";
    public int Row { get; set; }
    public int Col { get; set; }
    public int RowSpan { get; set; } = 1;
    public int ColSpan { get; set; } = 1;
}

public class Desk
{
    public int Id { get; set; }
    public int ZoneId { get; set; }
    public Zone Zone { get; set; } = null!;
    public string Number { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public int Row { get; set; }
    public int Col { get; set; }

    public bool HasMonitor { get; set; }
    public string MonitorDetails { get; set; } = "";
    public bool HasDockingUsbC { get; set; }
    public bool IsAdjustable { get; set; }
    public bool NearWindow { get; set; }
    public string PowerDetails { get; set; } = "2x Шуко + 2x USB";
    public string NetworkDetails { get; set; } = "Гигабитов LAN + Wi-Fi 6";
    public string ChairDetails { get; set; } = "Ергономичен офис стол";

    public bool IsAvailable { get; set; } = true;
    public string? UnavailableReason { get; set; }
}

public enum BookingStatus
{
    Confirmed = 0,
    CheckedIn = 1,
    Cancelled = 2
}

public enum CancelReason
{
    None = 0,
    ByUser = 1,
    NoCheckIn = 2,
    ByAdmin = 3,
    DeskUnavailable = 4,
    UserBlocked = 5
}

public class Booking
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public ApplicationUser User { get; set; } = null!;
    public int DeskId { get; set; }
    public Desk Desk { get; set; } = null!;
    public DateOnly Date { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public BookingStatus Status { get; set; }
    public CancelReason CancelReason { get; set; }
    public string? Note { get; set; }
    /// <summary>Еднократен токен от формата за потвърждение – пази от дублиране при повторно изпращане.</summary>
    public string? RequestToken { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public DateTime? CheckedInAtUtc { get; set; }
    public DateTime? CancelledAtUtc { get; set; }

    public string Code => $"RES-{1000 + Id}";
    public bool IsActive => Status != BookingStatus.Cancelled;
}

public enum AuditCategory
{
    Auth = 0,
    Booking = 1,
    Admin = 2,
    System = 3,
    Profile = 4
}

public enum AuditLevel
{
    Info = 0,
    Warning = 1,
    Error = 2
}

public class AuditEntry
{
    public long Id { get; set; }
    public DateTime TimestampUtc { get; set; }
    public string? ActorUserId { get; set; }
    public string ActorName { get; set; } = "";
    public AuditCategory Category { get; set; }
    public AuditLevel Level { get; set; }
    public string Action { get; set; } = "";
    public string Details { get; set; } = "";
}

/// <summary>Състояние на фоновите задачи (последно успешно изпълнение).</summary>
public class SystemJobState
{
    public string Key { get; set; } = "";
    public DateTime LastRunUtc { get; set; }
    public string LastResult { get; set; } = "";
}

public static class RoleNames
{
    public const string Admin = "Admin";
    public const string Employee = "Employee";
}
