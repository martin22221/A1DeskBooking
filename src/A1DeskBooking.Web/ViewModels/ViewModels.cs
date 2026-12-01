using System.ComponentModel.DataAnnotations;
using A1DeskBooking.Web.Models;
using A1DeskBooking.Web.Services;

namespace A1DeskBooking.Web.ViewModels;

// ---------------- Вход / регистрация ----------------
public class LoginVm
{
    [Required(ErrorMessage = "Въведете имейл адрес.")]
    [EmailAddress(ErrorMessage = "Невалиден имейл адрес.")]
    [Display(Name = "Имейл")]
    public string Email { get; set; } = "";

    [Required(ErrorMessage = "Въведете парола.")]
    [DataType(DataType.Password)]
    [Display(Name = "Парола")]
    public string Password { get; set; } = "";

    public string? ReturnUrl { get; set; }
}

public class RegisterVm
{
    [Required(ErrorMessage = "Въведете име и фамилия."), StringLength(120, MinimumLength = 3, ErrorMessage = "Името трябва да е между 3 и 120 символа.")]
    public string FullName { get; set; } = "";

    [Required(ErrorMessage = "Въведете имейл адрес."), EmailAddress(ErrorMessage = "Невалиден имейл адрес."), StringLength(120)]
    public string Email { get; set; } = "";

    [Required(ErrorMessage = "Въведете отдел."), StringLength(120)]
    public string Department { get; set; } = "";

    [Phone(ErrorMessage = "Невалиден телефонен номер."), StringLength(30)]
    public string? Phone { get; set; }

    [Required(ErrorMessage = "Въведете парола."), DataType(DataType.Password)]
    public string Password { get; set; } = "";

    [Required(ErrorMessage = "Повторете паролата."), DataType(DataType.Password)]
    [Compare(nameof(Password), ErrorMessage = "Паролите не съвпадат.")]
    public string ConfirmPassword { get; set; } = "";
}

// ---------------- Табло ----------------
public record FavoriteDeskInfo(Desk Desk, int TimesThisMonth, bool FromProfile);

public class DashboardVm
{
    public ApplicationUser User { get; set; } = null!;
    public DateOnly Today { get; set; }
    public DateTime Now { get; set; }
    public int ActiveCount { get; set; }
    public Booking? NextBooking { get; set; }
    public Booking? TodayBooking { get; set; }
    public FavoriteDeskInfo? FavoriteDesk { get; set; }
    public Office? Office { get; set; }
    public OccupancyInfo OfficeToday { get; set; } = new(0, 0, 0);
    public List<Booking> Upcoming { get; set; } = new();
    public int UpcomingTotal { get; set; }
}

// ---------------- Процес по резервация ----------------
/// <summary>Параметрите на резервацията – пренасят се между всички стъпки чрез адреса.</summary>
public class BookingQuery
{
    public DateOnly? Date { get; set; }
    public int? OfficeId { get; set; }
    public int? FloorId { get; set; }
    public int? ZoneId { get; set; }
    public bool Monitor { get; set; }
    public bool Docking { get; set; }
    public bool Adjustable { get; set; }
    public int? DeskId { get; set; }
    public int? EditId { get; set; }
    public string? View { get; set; }

    public bool HasFilters => Monitor || Docking || Adjustable;
    public bool Matches(Desk d) => (!Monitor || d.HasMonitor) && (!Docking || d.HasDockingUsbC) && (!Adjustable || d.IsAdjustable);

    public Dictionary<string, string> ToRoute(int? deskId = -1, int? zoneId = -1, bool? clearFilters = null)
    {
        var r = new Dictionary<string, string>();
        if (Date is not null) r["date"] = Date.Value.ToString("yyyy-MM-dd");
        if (OfficeId is not null) r["officeId"] = OfficeId.Value.ToString();
        if (FloorId is not null) r["floorId"] = FloorId.Value.ToString();
        var z = zoneId == -1 ? ZoneId : zoneId;
        if (z is not null) r["zoneId"] = z.Value.ToString();
        if (clearFilters != true)
        {
            if (Monitor) r["monitor"] = "true";
            if (Docking) r["docking"] = "true";
            if (Adjustable) r["adjustable"] = "true";
        }
        var d = deskId == -1 ? DeskId : deskId;
        if (d is not null) r["deskId"] = d.Value.ToString();
        if (EditId is not null) r["editId"] = EditId.Value.ToString();
        return r;
    }
}

public record OfficeOption(int Id, string Name, string ShortName, string Hours, List<FloorOption> Floors);
public record FloorOption(int Id, int Number, string Name, List<ZoneOption> Zones);
public record ZoneOption(int Id, string Code, string Name);

public class WizardBase
{
    public BookingQuery Q { get; set; } = new();
    public Booking? Editing { get; set; }
    public Office Office { get; set; } = null!;
    public Floor Floor { get; set; } = null!;
    public int Step { get; set; }
}

public class NewBookingVm : WizardBase
{
    public List<OfficeOption> Offices { get; set; } = new();
    public DateOnly MinDate { get; set; }
    public DateOnly MaxDate { get; set; }
    public OccupancyInfo FloorOccupancy { get; set; } = new(0, 0, 0);
    public ApplicationUser User { get; set; } = null!;
    public Zone? SelectedZone { get; set; }
}

public enum DeskState { Free, Occupied, Selected, Unavailable, Filtered }

public record DeskCell(Desk Desk, DeskState State)
{
    public string StateLabel => State switch
    {
        DeskState.Free => "Свободно",
        DeskState.Occupied => "Заето",
        DeskState.Selected => "Избрано",
        DeskState.Unavailable => "Недостъпно",
        DeskState.Filtered => "Не отговаря",
        _ => ""
    };
    public bool Selectable => State is DeskState.Free or DeskState.Selected;
}

public record ZoneSummary(Zone Zone, int Free, int Total);

public class MapVm : WizardBase
{
    public Zone Zone { get; set; } = null!;
    public List<DeskCell> Cells { get; set; } = new();
    public List<ZoneSummary> Zones { get; set; } = new();
    public DeskCell? Selected { get; set; }
    public int FreeInZone => Cells.Count(c => c.Selectable);
    public int FreeOnFloor => Zones.Sum(z => z.Free);
}

public class DetailsVm : WizardBase
{
    public Desk Desk { get; set; } = null!;
    public string RequestToken { get; set; } = "";
    public string? Note { get; set; }
}

public class ConfirmForm
{
    [Required] public int DeskId { get; set; }
    [Required] public DateOnly Date { get; set; }
    public int? EditId { get; set; }
    [StringLength(500, ErrorMessage = "Бележката може да е до 500 символа.")]
    public string? Note { get; set; }
    [StringLength(64)] public string? RequestToken { get; set; }
    public int? OfficeId { get; set; }
    public int? FloorId { get; set; }
    public int? ZoneId { get; set; }
    public bool Monitor { get; set; }
    public bool Docking { get; set; }
    public bool Adjustable { get; set; }
}

public class BookingViewVm
{
    public Booking Booking { get; set; } = null!;
    public DateTime Now { get; set; }
    public bool Changed { get; set; }
    public string? ModifyBlockedReason { get; set; }
    public string? CheckInBlockedReason { get; set; }
}

// ---------------- Моите резервации ----------------
public class MyBookingsVm
{
    public List<Booking> Items { get; set; } = new();
    public string? Status { get; set; }
    public string? Period { get; set; }
    public DateOnly? Date { get; set; }
    public string? Search { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int Total { get; set; }
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
    public DateTime Now { get; set; }
    public DateOnly Today => DateOnly.FromDateTime(Now);
    public int UpcomingActive { get; set; }
    public Booking? Next { get; set; }
    public int VisitsThisMonth { get; set; }
    public int BookingsThisMonth { get; set; }
    public FavoriteDeskInfo? FavoriteDesk { get; set; }
}

// ---------------- Профил ----------------
public class ProfileVm
{
    [Required(ErrorMessage = "Въведете име и фамилия."), StringLength(120, MinimumLength = 3, ErrorMessage = "Името трябва да е между 3 и 120 символа.")]
    public string FullName { get; set; } = "";

    [Required(ErrorMessage = "Въведете имейл адрес."), EmailAddress(ErrorMessage = "Невалиден имейл адрес."), StringLength(120)]
    public string Email { get; set; } = "";

    [Phone(ErrorMessage = "Невалиден телефонен номер."), StringLength(30)]
    public string? Phone { get; set; }

    public string Department { get; set; } = "";

    public bool NotifyEmail { get; set; }
    public bool NotifyReminder { get; set; }
    public bool NotifyWeeklyReport { get; set; }
    public bool NotifyChanges { get; set; }

    public int? FavoriteFloorId { get; set; }
    public int? FavoriteZoneId { get; set; }
    public int? FavoriteDeskId { get; set; }

    // Само за показване
    public List<OfficeOption> Offices { get; set; } = new();
    public List<DeskOption> Desks { get; set; } = new();
    public bool SmtpConfigured { get; set; }
    public ChangePasswordVm Password { get; set; } = new();
}

public record DeskOption(int Id, int ZoneId, string Number, string Summary);

public class ChangePasswordVm
{
    [Required(ErrorMessage = "Въведете текущата парола."), DataType(DataType.Password)]
    public string CurrentPassword { get; set; } = "";

    [Required(ErrorMessage = "Въведете нова парола."), DataType(DataType.Password)]
    public string NewPassword { get; set; } = "";

    [Required(ErrorMessage = "Повторете новата парола."), DataType(DataType.Password)]
    [Compare(nameof(NewPassword), ErrorMessage = "Новата парола и повторението не съвпадат.")]
    public string ConfirmPassword { get; set; } = "";
}

// ---------------- Администрация ----------------
public record UserRow(ApplicationUser User, bool IsAdmin);

public record ZoneOccupancy(Zone Zone, int Total, int Occupied, int Unavailable, List<DeskCell> Cells)
{
    public int Free => Total - Occupied - Unavailable;
    public int Percent => Total - Unavailable == 0 ? 0 : (int)Math.Round(100.0 * Occupied / (Total - Unavailable));
}

public class AdminDashboardVm
{
    public DateTime Now { get; set; }
    public DateOnly Today => DateOnly.FromDateTime(Now);
    public int TotalDesks { get; set; }
    public int UnavailableDesks { get; set; }
    public int OccupiedToday { get; set; }
    public int CheckedInToday { get; set; }
    public int ActiveUsers { get; set; }
    public int PendingUsers { get; set; }
    public List<OfficeOption> Offices { get; set; } = new();
    public Floor Floor { get; set; } = null!;
    public List<ZoneOccupancy> Zones { get; set; } = new();
    public List<AuditEntry> Events { get; set; } = new();
    public SystemJobState? AutoCancelJob { get; set; }

    public List<UserRow> Users { get; set; } = new();
    public string? Search { get; set; }
    public string? StatusFilter { get; set; }
    public string? RoleFilter { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int UsersTotal { get; set; }
    public int Pages => Math.Max(1, (int)Math.Ceiling(UsersTotal / (double)PageSize));
}

public class EditUserVm
{
    public string Id { get; set; } = "";
    [Required(ErrorMessage = "Въведете име и фамилия."), StringLength(120, MinimumLength = 3, ErrorMessage = "Името трябва да е между 3 и 120 символа.")]
    public string FullName { get; set; } = "";
    [Required(ErrorMessage = "Въведете имейл."), EmailAddress(ErrorMessage = "Невалиден имейл адрес.")]
    public string Email { get; set; } = "";
    [Required(ErrorMessage = "Въведете отдел."), StringLength(120)]
    public string Department { get; set; } = "";
    [Phone(ErrorMessage = "Невалиден телефонен номер."), StringLength(30)]
    public string? Phone { get; set; }
    public bool IsAdmin { get; set; }
    public UserStatus Status { get; set; }
    public int FutureBookings { get; set; }
    public List<Booking> RecentBookings { get; set; } = new();
}

public class LogsVm
{
    public List<AuditEntry> Items { get; set; } = new();
    public AuditCategory? Category { get; set; }
    public string? Search { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int Total { get; set; }
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
    public DateTime NowUtc { get; set; }
}

public class ExportVm
{
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public int? OfficeId { get; set; }
    public bool IncludeCancelled { get; set; } = true;
    public List<OfficeOption> Offices { get; set; } = new();
    public int PreviewCount { get; set; }
}

public class OfficeSettingsVm
{
    public List<Office> Offices { get; set; } = new();
    public Dictionary<int, int> FutureBookingsByDesk { get; set; } = new();
    public int? ZoneId { get; set; }
    public Zone? Zone { get; set; }
}

public class OfficeForm
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Въведете име."), StringLength(120)] public string Name { get; set; } = "";
    [Required(ErrorMessage = "Въведете кратко име."), StringLength(40)] public string ShortName { get; set; } = "";
    [Required(ErrorMessage = "Въведете град."), StringLength(60)] public string City { get; set; } = "";
    [Required(ErrorMessage = "Въведете адрес."), StringLength(200)] public string Address { get; set; } = "";
    [Required] public TimeOnly WorkdayStart { get; set; } = new(9, 0);
    [Required] public TimeOnly WorkdayEnd { get; set; } = new(18, 0);
    public bool OpenOnWeekends { get; set; }
    public bool IsActive { get; set; } = true;
}

public class FloorForm
{
    public int OfficeId { get; set; }
    [Range(-5, 100, ErrorMessage = "Невалиден номер на етаж.")] public int Number { get; set; }
    [Required(ErrorMessage = "Въведете име на етажа."), StringLength(60)] public string Name { get; set; } = "";
}

public class ZoneForm
{
    public int Id { get; set; }
    public int FloorId { get; set; }
    [Required(ErrorMessage = "Въведете код."), StringLength(10)] public string Code { get; set; } = "";
    [Required(ErrorMessage = "Въведете име."), StringLength(80)] public string Name { get; set; } = "";
    [StringLength(300)] public string? Description { get; set; }
    [Range(1, 12, ErrorMessage = "Колоните трябва да са между 1 и 12.")] public int GridColumns { get; set; } = 5;
    [Range(1, 12, ErrorMessage = "Редовете трябва да са между 1 и 12.")] public int GridRows { get; set; } = 4;
}

public class DeskForm
{
    public int Id { get; set; }
    public int ZoneId { get; set; }
    [Required(ErrorMessage = "Въведете номер."), StringLength(10), RegularExpression(@"^[0-9A-Za-z\-]+$", ErrorMessage = "Номерът може да съдържа цифри, латински букви и тире.")]
    public string Number { get; set; } = "";
    [Required(ErrorMessage = "Въведете кратко заглавие."), StringLength(60)] public string Title { get; set; } = "Стандартно място";
    [StringLength(500)] public string? Description { get; set; }
    [Range(1, 12, ErrorMessage = "Редът трябва да е между 1 и 12.")] public int Row { get; set; } = 1;
    [Range(1, 12, ErrorMessage = "Колоната трябва да е между 1 и 12.")] public int Col { get; set; } = 1;
    public bool HasMonitor { get; set; }
    [StringLength(80)] public string? MonitorDetails { get; set; }
    public bool HasDockingUsbC { get; set; }
    public bool IsAdjustable { get; set; }
    public bool NearWindow { get; set; }
    [StringLength(80)] public string? PowerDetails { get; set; }
    [StringLength(80)] public string? NetworkDetails { get; set; }
    [StringLength(80)] public string? ChairDetails { get; set; }
}

public class DeskAvailabilityVm
{
    public Desk Desk { get; set; } = null!;
    public List<Booking> AffectedBookings { get; set; } = new();
    [Required(ErrorMessage = "Въведете причина."), StringLength(200)] public string Reason { get; set; } = "";
}
