using A1DeskBooking.Web.Data;
using A1DeskBooking.Web.Infrastructure;
using A1DeskBooking.Web.Models;
using A1DeskBooking.Web.Services;
using A1DeskBooking.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace A1DeskBooking.Web.Controllers;

public class BookingController : Controller
{
    private readonly AppDbContext _db;
    private readonly BookingService _svc;
    private readonly SofiaTime _time;

    public BookingController(AppDbContext db, BookingService svc, SofiaTime time)
    {
        _db = db;
        _svc = svc;
        _time = time;
    }

    private string UserId => User.Id();

    // ================= Общо разрешаване на параметрите =================
    private record Resolved(Office Office, Floor Floor, Zone? Zone, DateOnly Date, Booking? Editing);

    private async Task<(Resolved? Value, IActionResult? Redirect)> ResolveAsync(BookingQuery q)
    {
        var user = HttpContext.CurrentUser()!;
        Booking? editing = null;
        if (q.EditId is not null)
        {
            editing = await _svc.GetOwnAsync(UserId, q.EditId.Value);
            if (editing is null) return (null, NotFound());
            var err = BookingRules.CanModify(editing, _time.Now);
            if (err is not null)
            {
                TempData["Error"] = err;
                return (null, RedirectToAction(nameof(View), new { id = editing.Id }));
            }
        }

        var offices = await _db.Offices.Where(o => o.IsActive)
            .Include(o => o.Floors).ThenInclude(f => f.Zones)
            .OrderBy(o => o.Id).ToListAsync();
        if (offices.Count == 0 || offices.All(o => o.Floors.Count == 0))
        {
            TempData["Error"] = "Няма конфигурирани офиси за резервация.";
            return (null, RedirectToAction("Index", "Home"));
        }

        // Ако е подадено бюро – то определя офиса, етажа и зоната
        if (q.DeskId is not null)
        {
            var deskZone = await _db.Desks.Where(d => d.Id == q.DeskId).Select(d => new { d.ZoneId, d.Zone.FloorId, d.Zone.Floor.OfficeId }).FirstOrDefaultAsync();
            if (deskZone is null) q.DeskId = null;
            else { q.OfficeId = deskZone.OfficeId; q.FloorId = deskZone.FloorId; q.ZoneId = deskZone.ZoneId; }
        }

        var favFloor = user.FavoriteFloorId;
        var editFloorId = editing?.Desk.Zone.FloorId;
        Office? office = offices.FirstOrDefault(o => o.Id == q.OfficeId)
            ?? offices.FirstOrDefault(o => o.Floors.Any(f => f.Id == (q.FloorId ?? editFloorId ?? favFloor)))
            ?? offices.First(o => o.Floors.Count > 0);
        if (office.Floors.Count == 0) office = offices.First(o => o.Floors.Count > 0);

        var floors = office.Floors.OrderBy(f => f.Number).ToList();
        var floor = floors.FirstOrDefault(f => f.Id == q.FloorId)
            ?? floors.FirstOrDefault(f => f.Id == (editFloorId ?? favFloor))
            ?? floors.First();

        var zone = floor.Zones.FirstOrDefault(z => z.Id == q.ZoneId);
        if (zone is null && q.ZoneId is null && q.OfficeId is null && q.FloorId is null)
            zone = floor.Zones.FirstOrDefault(z => z.Id == (editing?.Desk.ZoneId ?? user.FavoriteZoneId));

        var date = q.Date ?? editing?.Date ?? DefaultDate(office);

        q.OfficeId = office.Id;
        q.FloorId = floor.Id;
        q.ZoneId = zone?.Id;
        q.Date = date;
        return (new Resolved(office, floor, zone, date, editing), null);
    }

    private DateOnly DefaultDate(Office office)
    {
        var d = BookingRules.FirstBookableDate(_time.Now);
        while (!office.OpenOnWeekends && d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) d = d.AddDays(1);
        return d;
    }

    // ================= Стъпка 1: Параметри =================
    [HttpGet]
    public async Task<IActionResult> New(BookingQuery q)
    {
        var (r, redirect) = await ResolveAsync(q);
        if (redirect is not null) return redirect;

        var vm = new NewBookingVm
        {
            Step = 1,
            Q = q,
            Editing = r!.Editing,
            Office = r.Office,
            Floor = r.Floor,
            SelectedZone = r.Zone,
            User = HttpContext.CurrentUser()!,
            Offices = await _svc.OfficeOptionsAsync(),
            MinDate = BookingRules.FirstBookableDate(_time.Now),
            MaxDate = BookingRules.LastBookableDate(_time.Today),
            FloorOccupancy = await _svc.OccupancyAsync(r.Date, floorId: r.Floor.Id)
        };
        if (vm.User.FavoriteDeskId is not null)
            vm.User.FavoriteDesk ??= await _db.Desks.Include(d => d.Zone).ThenInclude(z => z.Floor).ThenInclude(f => f.Office)
                .FirstOrDefaultAsync(d => d.Id == vm.User.FavoriteDeskId);
        return View(vm);
    }

    /// <summary>Заетост за етаж и дата – за страничната карта на стъпка 1.</summary>
    [HttpGet]
    public async Task<IActionResult> Occupancy(DateOnly date, int floorId)
    {
        var floor = await _db.Floors.Include(f => f.Office).FirstOrDefaultAsync(f => f.Id == floorId);
        if (floor is null) return NotFound();
        var occ = await _svc.OccupancyAsync(date, floorId: floorId);
        var dateError = BookingRules.ValidateDate(date, floor.Office, _time.Now);
        return Json(new { occ.Percent, occ.Free, occ.Occupied, occ.Bookable, floor = floor.Name, date = Fmt.Date(date), dateError });
    }

    // ================= Стъпка 2: Карта / списък =================
    [HttpGet]
    public async Task<IActionResult> Map(BookingQuery q)
    {
        var (r, redirect) = await ResolveAsync(q);
        if (redirect is not null) return redirect;

        var dateError = BookingRules.ValidateDate(r!.Date, r.Office, _time.Now);
        if (dateError is not null)
        {
            TempData["Error"] = dateError;
            return RedirectToAction(nameof(New), q.ToRoute());
        }

        var zones = await _db.Zones.Where(z => z.FloorId == r.Floor.Id)
            .Include(z => z.Desks).Include(z => z.Features)
            .OrderBy(z => z.Code).ToListAsync();
        var occupied = await _svc.OccupiedDeskIdsAsync(r.Date, q.EditId);

        DeskState StateOf(Desk d) =>
            !d.IsAvailable ? DeskState.Unavailable
            : occupied.Contains(d.Id) ? DeskState.Occupied
            : !q.Matches(d) ? DeskState.Filtered
            : d.Id == q.DeskId ? DeskState.Selected
            : DeskState.Free;

        var summaries = zones.Select(z => new ZoneSummary(z,
            z.Desks.Count(d => StateOf(d) is DeskState.Free or DeskState.Selected), z.Desks.Count)).ToList();

        var zone = zones.FirstOrDefault(z => z.Id == r.Zone?.Id)
            ?? summaries.Where(s => s.Free > 0).Select(s => s.Zone).FirstOrDefault()
            ?? zones.FirstOrDefault();
        if (zone is null)
        {
            TempData["Error"] = "На избрания етаж няма конфигурирани зони.";
            return RedirectToAction(nameof(New), q.ToRoute());
        }
        q.ZoneId = zone.Id;

        var cells = zone.Desks.OrderBy(d => d.Row).ThenBy(d => d.Col).Select(d => new DeskCell(d, StateOf(d))).ToList();
        var selected = cells.FirstOrDefault(c => c.Desk.Id == q.DeskId);
        if (q.DeskId is not null && (selected is null || !selected.Selectable))
        {
            if (selected is not null)
                TempData["Error"] = $"Бюро {selected.Desk.Number} не може да бъде избрано ({selected.StateLabel.ToLower()}).";
            q.DeskId = null;
            selected = null;
        }

        return View(new MapVm
        {
            Step = 2, Q = q, Editing = r.Editing, Office = r.Office, Floor = r.Floor,
            Zone = zone, Cells = cells, Zones = summaries, Selected = selected
        });
    }

    // ================= Стъпка 3: Детайли и потвърждение =================
    [HttpGet]
    public async Task<IActionResult> Details(BookingQuery q)
    {
        if (q.DeskId is null) return RedirectToAction(nameof(Map), q.ToRoute());
        var (r, redirect) = await ResolveAsync(q);
        if (redirect is not null) return redirect;

        var dateError = BookingRules.ValidateDate(r!.Date, r.Office, _time.Now);
        if (dateError is not null)
        {
            TempData["Error"] = dateError;
            return RedirectToAction(nameof(New), q.ToRoute(deskId: null));
        }

        var desk = await _db.Desks.Include(d => d.Zone).FirstOrDefaultAsync(d => d.Id == q.DeskId);
        var occupied = await _svc.OccupiedDeskIdsAsync(r.Date, q.EditId);
        if (desk is null || !desk.IsAvailable || occupied.Contains(desk.Id))
        {
            TempData["Error"] = desk is null ? "Бюрото не е намерено."
                : !desk.IsAvailable ? $"Бюро {desk.Number} е недостъпно."
                : $"Бюро {desk.Number} вече е заето за {Fmt.Date(r.Date)}. Изберете друго.";
            return RedirectToAction(nameof(Map), q.ToRoute(deskId: null));
        }

        return View(new DetailsVm
        {
            Step = 3, Q = q, Editing = r.Editing, Office = r.Office, Floor = r.Floor, Desk = desk,
            RequestToken = Guid.NewGuid().ToString("N"),
            Note = r.Editing?.Note
        });
    }

    [HttpPost]
    public async Task<IActionResult> Confirm(ConfirmForm f)
    {
        var back = new BookingQuery
        {
            Date = f.Date, OfficeId = f.OfficeId, FloorId = f.FloorId, ZoneId = f.ZoneId,
            Monitor = f.Monitor, Docking = f.Docking, Adjustable = f.Adjustable, EditId = f.EditId, DeskId = f.DeskId
        };
        if (!ModelState.IsValid)
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
            return RedirectToAction(nameof(Details), back.ToRoute());
        }

        var result = f.EditId is not null
            ? await _svc.ChangeAsync(UserId, f.EditId.Value, f.DeskId, f.Date, f.Note)
            : await _svc.CreateAsync(UserId, f.DeskId, f.Date, f.Note, f.RequestToken);

        if (!result.Success)
        {
            TempData["Error"] = result.Message;
            if (f.EditId is not null && result.Message.Contains("Промяна и анулиране"))
                return RedirectToAction(nameof(View), new { id = f.EditId });
            return RedirectToAction(nameof(Map), back.ToRoute(deskId: null));
        }
        // PRG: обновяването на страницата за успех не създава дубликат
        return RedirectToAction(nameof(Success), new { id = result.Booking!.Id, changed = f.EditId is not null ? 1 : (int?)null });
    }

    // ================= Стъпка 4: Успех =================
    [HttpGet]
    public async Task<IActionResult> Success(int id, int? changed)
    {
        var b = await _svc.GetOwnAsync(UserId, id);
        if (b is null) return NotFound();
        return View(new BookingViewVm { Booking = b, Now = _time.Now, Changed = changed == 1 });
    }

    // ================= Преглед, промяна, анулиране, чекиране =================
    [HttpGet]
    public async Task<IActionResult> View(int id)
    {
        var b = await _svc.GetOwnAsync(UserId, id);
        if (b is null) return NotFound();
        var now = _time.Now;
        return View("View", new BookingViewVm
        {
            Booking = b, Now = now,
            ModifyBlockedReason = BookingRules.CanModify(b, now),
            CheckInBlockedReason = BookingRules.CanCheckIn(b, now)
        });
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var b = await _svc.GetOwnAsync(UserId, id);
        if (b is null) return NotFound();
        var err = BookingRules.CanModify(b, _time.Now);
        if (err is not null)
        {
            TempData["Error"] = err;
            return RedirectToAction(nameof(View), new { id });
        }
        return RedirectToAction(nameof(New), new
        {
            editId = b.Id, date = Fmt.Iso(b.Date), officeId = b.Desk.Zone.Floor.OfficeId, floorId = b.Desk.Zone.FloorId, zoneId = b.Desk.ZoneId
        });
    }

    [HttpGet]
    public async Task<IActionResult> CancelConfirm(int id, string? returnUrl)
    {
        var b = await _svc.GetOwnAsync(UserId, id);
        if (b is null) return NotFound();
        ViewBag.ReturnUrl = SafeReturn(returnUrl);
        return View(new BookingViewVm { Booking = b, Now = _time.Now, ModifyBlockedReason = BookingRules.CanModify(b, _time.Now) });
    }

    [HttpPost]
    public async Task<IActionResult> Cancel(int id, string? returnUrl)
    {
        var res = await _svc.CancelAsync(UserId, id);
        if (res.Booking is null && !res.Success && res.Message == "Резервацията не е намерена.") return NotFound();
        TempData[res.Success ? "Success" : "Error"] = res.Message;
        return LocalRedirect(SafeReturn(returnUrl) ?? Url.Action("Index", "MyBookings")!);
    }

    [HttpPost]
    public async Task<IActionResult> CheckIn(int id, string? returnUrl)
    {
        var res = await _svc.CheckInAsync(UserId, id);
        if (!res.Success && res.Message == "Резервацията не е намерена.") return NotFound();
        TempData[res.Success ? "Success" : "Error"] = res.Message;
        return LocalRedirect(SafeReturn(returnUrl) ?? Url.Action("Index", "Home")!);
    }

    [HttpGet]
    public async Task<IActionResult> Ics(int id)
    {
        var b = await _svc.GetOwnAsync(UserId, id);
        if (b is null) return NotFound();
        if (b.Status == BookingStatus.Cancelled)
        {
            TempData["Error"] = "Анулирана резервация не може да се добави в календар.";
            return RedirectToAction(nameof(View), new { id });
        }
        var ics = IcsBuilder.Build(b, _time.UtcNow);
        return File(System.Text.Encoding.UTF8.GetBytes(ics), "text/calendar; charset=utf-8", $"rezervacia-{b.Code}.ics");
    }

    private string? SafeReturn(string? url) => !string.IsNullOrEmpty(url) && Url.IsLocalUrl(url) ? url : null;
}
