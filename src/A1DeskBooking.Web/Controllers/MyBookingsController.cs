using A1DeskBooking.Web.Data;
using A1DeskBooking.Web.Infrastructure;
using A1DeskBooking.Web.Models;
using A1DeskBooking.Web.Services;
using A1DeskBooking.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace A1DeskBooking.Web.Controllers;

public class MyBookingsController : Controller
{
    private const int PageSize = 10;
    private readonly AppDbContext _db;
    private readonly BookingService _svc;
    private readonly SofiaTime _time;

    public MyBookingsController(AppDbContext db, BookingService svc, SofiaTime time)
    {
        _db = db;
        _svc = svc;
        _time = time;
    }

    public async Task<IActionResult> Index(string? status, string? period, DateOnly? date, string? q, int page = 1)
    {
        var user = HttpContext.CurrentUser()!;
        var today = _time.Today;
        // Само собствените резервации на текущия потребител
        var query = _svc.WithDetails(_db.Bookings).Where(b => b.UserId == user.Id);

        query = status switch
        {
            "confirmed" => query.Where(b => b.Status == BookingStatus.Confirmed),
            "checkedin" => query.Where(b => b.Status == BookingStatus.CheckedIn),
            "cancelled" => query.Where(b => b.Status == BookingStatus.Cancelled),
            "active" => query.Where(b => b.Status != BookingStatus.Cancelled),
            _ => query
        };
        query = period switch
        {
            "upcoming" => query.Where(b => b.Date >= today),
            "past" => query.Where(b => b.Date < today),
            _ => query
        };
        if (date is not null) query = query.Where(b => b.Date == date);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            var codeId = term.StartsWith("RES-", StringComparison.OrdinalIgnoreCase) && int.TryParse(term[4..], out var n) ? n - 1000 : -1;
            query = query.Where(b => b.Desk.Number.Contains(term) || b.Desk.Zone.Floor.Office.Name.Contains(term)
                || b.Desk.Zone.Floor.Office.ShortName.Contains(term) || b.Desk.Zone.Name.Contains(term) || b.Desk.Zone.Code.Contains(term)
                || b.Id == codeId);
        }

        // Предстоящите първо (най-близките отгоре), след това миналите (най-новите отгоре)
        var keys = await query.Select(b => new { b.Id, b.Date }).ToListAsync();
        var ordered = keys.OrderBy(k => k.Date < today)
            .ThenBy(k => k.Date >= today ? k.Date.DayNumber : -k.Date.DayNumber)
            .ThenByDescending(k => k.Id)
            .Select(k => k.Id).ToList();
        var total = ordered.Count;
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling(total / (double)PageSize)));
        var pageIds = ordered.Skip((page - 1) * PageSize).Take(PageSize).ToList();
        var loaded = await _svc.WithDetails(_db.Bookings).Where(b => pageIds.Contains(b.Id)).ToListAsync();
        var items = pageIds.Select(id => loaded.First(b => b.Id == id)).ToList();

        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var monthEnd = monthStart.AddMonths(1);
        var mine = _db.Bookings.Where(b => b.UserId == user.Id);

        var vm = new MyBookingsVm
        {
            Items = items, Status = status, Period = period, Date = date, Search = q, Page = page, PageSize = PageSize, Total = total,
            Now = _time.Now,
            UpcomingActive = await mine.CountAsync(b => b.Date >= today && b.Status != BookingStatus.Cancelled),
            Next = await _svc.WithDetails(mine).Where(b => b.Date >= today && b.Status != BookingStatus.Cancelled).OrderBy(b => b.Date).FirstOrDefaultAsync(),
            // Посещение = реално потвърдено присъствие (чекиране), не просто направена резервация
            VisitsThisMonth = await mine.CountAsync(b => b.Date >= monthStart && b.Date < monthEnd && b.Status == BookingStatus.CheckedIn),
            BookingsThisMonth = await mine.CountAsync(b => b.Date >= monthStart && b.Date < monthEnd),
            FavoriteDesk = await _svc.FavoriteDeskAsync(user)
        };
        return View(vm);
    }
}
