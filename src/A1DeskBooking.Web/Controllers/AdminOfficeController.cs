using A1DeskBooking.Web.Data;
using A1DeskBooking.Web.Infrastructure;
using A1DeskBooking.Web.Models;
using A1DeskBooking.Web.Services;
using A1DeskBooking.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace A1DeskBooking.Web.Controllers;

[Authorize(Roles = RoleNames.Admin)]
[Route("Admin/Office/{action=Index}/{id?}")]
public class AdminOfficeController : Controller
{
    private readonly AppDbContext _db;
    private readonly BookingService _svc;
    private readonly AuditService _audit;
    private readonly SofiaTime _time;

    public AdminOfficeController(AppDbContext db, BookingService svc, AuditService audit, SofiaTime time)
    {
        _db = db;
        _svc = svc;
        _audit = audit;
        _time = time;
    }

    private ApplicationUser Me => HttpContext.CurrentUser()!;

    public async Task<IActionResult> Index(int? zoneId)
    {
        var today = _time.Today;
        var offices = await _db.Offices.Include(o => o.Floors).ThenInclude(f => f.Zones).ThenInclude(z => z.Desks)
            .OrderBy(o => o.Id).ToListAsync();
        var zone = zoneId is null ? null : await _db.Zones.Include(z => z.Desks).Include(z => z.Features).Include(z => z.Floor).ThenInclude(f => f.Office)
            .FirstOrDefaultAsync(z => z.Id == zoneId);
        var future = await _db.Bookings.Where(b => b.Date >= today && b.Status != BookingStatus.Cancelled)
            .GroupBy(b => b.DeskId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        return View(new OfficeSettingsVm { Offices = offices, Zone = zone, ZoneId = zoneId, FutureBookingsByDesk = future });
    }

    // ---------- Офис ----------
    [HttpGet]
    public async Task<IActionResult> EditOffice(int id)
    {
        if (id == 0) return View(new OfficeForm());
        var o = await _db.Offices.FindAsync(id);
        if (o is null) return NotFound();
        return View(new OfficeForm
        {
            Id = o.Id, Name = o.Name, ShortName = o.ShortName, City = o.City, Address = o.Address,
            WorkdayStart = o.WorkdayStart, WorkdayEnd = o.WorkdayEnd, OpenOnWeekends = o.OpenOnWeekends, IsActive = o.IsActive
        });
    }

    [HttpPost]
    public async Task<IActionResult> EditOffice(OfficeForm f)
    {
        if (f.WorkdayEnd <= f.WorkdayStart) ModelState.AddModelError(nameof(f.WorkdayEnd), "Краят на работния ден трябва да е след началото.");
        if (f.WorkdayStart > BookingRules.CheckInCloses)
            ModelState.AddModelError(nameof(f.WorkdayStart), $"Работният ден трябва да започва най-късно в {BookingRules.CheckInCloses:HH\\:mm} ч., за да има валиден прозорец за чекиране.");
        if (!ModelState.IsValid) return View(f);

        var o = f.Id == 0 ? new Office() : await _db.Offices.FindAsync(f.Id);
        if (o is null) return NotFound();
        var hoursChanged = f.Id != 0 && (o.WorkdayStart != f.WorkdayStart || o.WorkdayEnd != f.WorkdayEnd);
        o.Name = f.Name.Trim(); o.ShortName = f.ShortName.Trim(); o.City = f.City.Trim(); o.Address = f.Address.Trim();
        o.WorkdayStart = f.WorkdayStart; o.WorkdayEnd = f.WorkdayEnd; o.OpenOnWeekends = f.OpenOnWeekends; o.IsActive = f.IsActive;
        if (f.Id == 0) _db.Offices.Add(o);
        _audit.Add(AuditCategory.Admin, f.Id == 0 ? "Нов офис" : "Промяна на офис",
            $"{o.Name}: работно време {o.WorkdayStart:HH\\:mm}–{o.WorkdayEnd:HH\\:mm}{(o.IsActive ? "" : ", неактивен")}", Me.Id, Me.FullName);
        await _db.SaveChangesAsync();
        TempData["Success"] = hoursChanged
            ? "Офисът е записан. Новото работно време важи за новите резервации; съществуващите запазват часовете си."
            : "Офисът е записан.";
        return RedirectToAction(nameof(Index));
    }

    // ---------- Етаж ----------
    [HttpPost]
    public async Task<IActionResult> AddFloor(FloorForm f)
    {
        if (!await _db.Offices.AnyAsync(o => o.Id == f.OfficeId)) return NotFound();
        if (await _db.Floors.AnyAsync(x => x.OfficeId == f.OfficeId && x.Number == f.Number))
            ModelState.AddModelError(nameof(f.Number), "Етаж с този номер вече съществува в офиса.");
        if (!ModelState.IsValid)
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
            return RedirectToAction(nameof(Index));
        }
        _db.Floors.Add(new Floor { OfficeId = f.OfficeId, Number = f.Number, Name = f.Name.Trim() });
        _audit.Add(AuditCategory.Admin, "Нов етаж", $"{f.Name} (офис #{f.OfficeId})", Me.Id, Me.FullName);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Етажът „{f.Name}“ е добавен. Добавете зони и бюра към него.";
        return RedirectToAction(nameof(Index));
    }

    // ---------- Зона ----------
    [HttpGet]
    public async Task<IActionResult> EditZone(int id, int? floorId)
    {
        if (id == 0)
        {
            var floor = await _db.Floors.Include(f => f.Office).FirstOrDefaultAsync(f => f.Id == floorId);
            if (floor is null) return NotFound();
            ViewBag.FloorTitle = $"{floor.Office.Name} · {floor.Name}";
            return View(new ZoneForm { FloorId = floor.Id });
        }
        var z = await _db.Zones.Include(x => x.Floor).ThenInclude(f => f.Office).FirstOrDefaultAsync(x => x.Id == id);
        if (z is null) return NotFound();
        ViewBag.FloorTitle = $"{z.Floor.Office.Name} · {z.Floor.Name}";
        return View(new ZoneForm { Id = z.Id, FloorId = z.FloorId, Code = z.Code, Name = z.Name, Description = z.Description, GridColumns = z.GridColumns, GridRows = z.GridRows });
    }

    [HttpPost]
    public async Task<IActionResult> EditZone(ZoneForm f)
    {
        if (!await _db.Floors.AnyAsync(x => x.Id == f.FloorId)) return NotFound();
        if (await _db.Zones.AnyAsync(z => z.FloorId == f.FloorId && z.Code == f.Code.Trim() && z.Id != f.Id))
            ModelState.AddModelError(nameof(f.Code), "Зона с този код вече съществува на етажа.");
        if (f.Id != 0)
        {
            var outside = await _db.Desks.AnyAsync(d => d.ZoneId == f.Id && (d.Row > f.GridRows || d.Col > f.GridColumns))
                || await _db.MapFeatures.AnyAsync(m => m.ZoneId == f.Id && (m.Row > f.GridRows || m.Col + m.ColSpan - 1 > f.GridColumns));
            if (outside) ModelState.AddModelError(nameof(f.GridColumns), "Има бюра или елементи извън новия размер на схемата.");
        }
        if (!ModelState.IsValid)
        {
            ViewBag.FloorTitle = "";
            return View(f);
        }
        var z = f.Id == 0 ? new Zone { FloorId = f.FloorId } : await _db.Zones.FindAsync(f.Id);
        if (z is null) return NotFound();
        z.Code = f.Code.Trim(); z.Name = f.Name.Trim(); z.Description = f.Description?.Trim() ?? "";
        z.GridColumns = f.GridColumns; z.GridRows = f.GridRows;
        if (f.Id == 0) _db.Zones.Add(z);
        _audit.Add(AuditCategory.Admin, f.Id == 0 ? "Нова зона" : "Промяна на зона", $"{z.Code} {z.Name}", Me.Id, Me.FullName);
        await _db.SaveChangesAsync();
        TempData["Success"] = "Зоната е записана.";
        return RedirectToAction(nameof(Index), new { zoneId = z.Id });
    }

    // ---------- Бюро ----------
    [HttpGet]
    public async Task<IActionResult> EditDesk(int id, int? zoneId)
    {
        if (id == 0)
        {
            var zone = await _db.Zones.FindAsync(zoneId);
            if (zone is null) return NotFound();
            return View(new DeskForm { ZoneId = zone.Id, HasMonitor = true, HasDockingUsbC = true, MonitorDetails = "24\" Dell Full HD", PowerDetails = "2x Шуко", NetworkDetails = "Гигабитов LAN + Wi-Fi 6", ChairDetails = "Ергономичен офис стол" });
        }
        var d = await _db.Desks.FindAsync(id);
        if (d is null) return NotFound();
        return View(new DeskForm
        {
            Id = d.Id, ZoneId = d.ZoneId, Number = d.Number, Title = d.Title, Description = d.Description, Row = d.Row, Col = d.Col,
            HasMonitor = d.HasMonitor, MonitorDetails = d.MonitorDetails, HasDockingUsbC = d.HasDockingUsbC, IsAdjustable = d.IsAdjustable,
            NearWindow = d.NearWindow, PowerDetails = d.PowerDetails, NetworkDetails = d.NetworkDetails, ChairDetails = d.ChairDetails
        });
    }

    [HttpPost]
    public async Task<IActionResult> EditDesk(DeskForm f)
    {
        var zone = await _db.Zones.Include(z => z.Desks).Include(z => z.Features).FirstOrDefaultAsync(z => z.Id == f.ZoneId);
        if (zone is null) return NotFound();
        var floorDeskNumbers = await _db.Desks.Where(d => d.Zone.FloorId == zone.FloorId && d.Id != f.Id).Select(d => d.Number).ToListAsync();
        if (floorDeskNumbers.Contains(f.Number.Trim())) ModelState.AddModelError(nameof(f.Number), "Бюро с този номер вече съществува на етажа.");
        if (f.Row > zone.GridRows || f.Col > zone.GridColumns)
            ModelState.AddModelError(nameof(f.Row), $"Позицията е извън схемата на зоната ({zone.GridRows} реда × {zone.GridColumns} колони).");
        if (zone.Desks.Any(d => d.Id != f.Id && d.Row == f.Row && d.Col == f.Col)
            || zone.Features.Any(m => m.Row == f.Row && f.Col >= m.Col && f.Col < m.Col + m.ColSpan))
            ModelState.AddModelError(nameof(f.Col), "Позицията вече е заета от друго бюро или елемент от схемата.");
        if (!ModelState.IsValid) return View(f);

        var desk = f.Id == 0 ? new Desk { ZoneId = zone.Id } : await _db.Desks.FindAsync(f.Id);
        if (desk is null) return NotFound();
        desk.Number = f.Number.Trim(); desk.Title = f.Title.Trim(); desk.Description = f.Description?.Trim() ?? "";
        desk.Row = f.Row; desk.Col = f.Col; desk.HasMonitor = f.HasMonitor; desk.MonitorDetails = f.HasMonitor ? f.MonitorDetails?.Trim() ?? "" : "";
        desk.HasDockingUsbC = f.HasDockingUsbC; desk.IsAdjustable = f.IsAdjustable; desk.NearWindow = f.NearWindow;
        desk.PowerDetails = f.PowerDetails?.Trim() ?? ""; desk.NetworkDetails = f.NetworkDetails?.Trim() ?? ""; desk.ChairDetails = f.ChairDetails?.Trim() ?? "";
        if (f.Id == 0) _db.Desks.Add(desk);
        _audit.Add(AuditCategory.Admin, f.Id == 0 ? "Ново бюро" : "Промяна на бюро",
            $"Бюро {desk.Number} (зона {zone.Code}): монитор {(desk.HasMonitor ? "да" : "не")}, USB-C {(desk.HasDockingUsbC ? "да" : "не")}, регулируемо {(desk.IsAdjustable ? "да" : "не")}",
            Me.Id, Me.FullName);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Бюро {desk.Number} е записано.";
        return RedirectToAction(nameof(Index), new { zoneId = zone.Id });
    }

    // ---------- Наличност на бюро ----------
    [HttpGet]
    public async Task<IActionResult> Availability(int id)
    {
        var desk = await _db.Desks.Include(d => d.Zone).ThenInclude(z => z.Floor).ThenInclude(f => f.Office).FirstOrDefaultAsync(d => d.Id == id);
        if (desk is null) return NotFound();
        var today = _time.Today;
        return View(new DeskAvailabilityVm
        {
            Desk = desk,
            Reason = desk.UnavailableReason ?? "",
            AffectedBookings = await _svc.WithDetails(_db.Bookings)
                .Where(b => b.DeskId == id && b.Date >= today && b.Status != BookingStatus.Cancelled).OrderBy(b => b.Date).ToListAsync()
        });
    }

    /// <summary>
    /// Маркира бюро като недостъпно. Ако има бъдещи активни резервации, изисква изрично потвърждение
    /// и ги анулира прозрачно (с причина и одитен запис), вместо да ги нарушава мълчаливо.
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> MarkUnavailable(int id, string? reason, bool confirmCancel, int expectedAffected)
    {
        var desk = await _db.Desks.Include(d => d.Zone).FirstOrDefaultAsync(d => d.Id == id);
        if (desk is null) return NotFound();
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 200)
        {
            TempData["Error"] = "Въведете причина (до 200 символа).";
            return RedirectToAction(nameof(Availability), new { id });
        }
        var today = _time.Today;
        var affected = await _db.Bookings.Include(b => b.User)
            .Where(b => b.DeskId == id && b.Date >= today && b.Status != BookingStatus.Cancelled).ToListAsync();

        // Резервация с вече потвърдено присъствие днес не се анулира автоматично
        var checkedIn = affected.Where(b => b.Status == BookingStatus.CheckedIn).ToList();
        var toCancel = affected.Where(b => b.Status == BookingStatus.Confirmed).ToList();

        if (toCancel.Count > 0 && (!confirmCancel || expectedAffected != toCancel.Count))
        {
            TempData["Error"] = $"Бюрото има {toCancel.Count} предстоящи резервации. Прегледайте ги и потвърдете анулирането изрично.";
            return RedirectToAction(nameof(Availability), new { id });
        }
        foreach (var b in toCancel)
        {
            b.Status = BookingStatus.Cancelled;
            b.CancelReason = CancelReason.DeskUnavailable;
            b.CancelledAtUtc = _time.UtcNow;
        }
        desk.IsAvailable = false;
        desk.UnavailableReason = reason.Trim();
        _audit.Add(AuditCategory.Admin, "Бюро маркирано като недостъпно",
            $"Бюро {desk.Number} (зона {desk.Zone.Code}) – {desk.UnavailableReason}." +
            (toCancel.Count > 0 ? $" Анулирани резервации: {string.Join(", ", toCancel.Select(b => $"{b.Code} ({b.User.FullName}, {Fmt.Date(b.Date)})"))}." : "") +
            (checkedIn.Count > 0 ? $" Запазена днешна чекирана резервация: {string.Join(", ", checkedIn.Select(b => b.Code))}." : ""),
            Me.Id, Me.FullName, AuditLevel.Warning);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Бюро {desk.Number} е недостъпно за нови резервации." +
            (toCancel.Count > 0 ? $" Анулирани резервации: {toCancel.Count}." : "") +
            (checkedIn.Count > 0 ? " Днешната чекирана резервация е запазена." : "");
        return RedirectToAction(nameof(Index), new { zoneId = desk.ZoneId });
    }

    [HttpPost]
    public async Task<IActionResult> MarkAvailable(int id)
    {
        var desk = await _db.Desks.Include(d => d.Zone).FirstOrDefaultAsync(d => d.Id == id);
        if (desk is null) return NotFound();
        desk.IsAvailable = true;
        desk.UnavailableReason = null;
        _audit.Add(AuditCategory.Admin, "Бюро отново достъпно", $"Бюро {desk.Number} (зона {desk.Zone.Code})", Me.Id, Me.FullName);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Бюро {desk.Number} отново е достъпно.";
        return RedirectToAction(nameof(Index), new { zoneId = desk.ZoneId });
    }
}
