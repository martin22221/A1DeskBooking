using A1DeskBooking.Web.Data;
using A1DeskBooking.Web.Infrastructure;
using A1DeskBooking.Web.Models;
using A1DeskBooking.Web.Services;
using A1DeskBooking.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace A1DeskBooking.Web.Controllers;

public class HomeController : Controller
{
    private readonly AppDbContext _db;
    private readonly BookingService _bookings;
    private readonly SofiaTime _time;

    public HomeController(AppDbContext db, BookingService bookings, SofiaTime time)
    {
        _db = db;
        _bookings = bookings;
        _time = time;
    }

    public async Task<IActionResult> Index()
    {
        var user = HttpContext.CurrentUser()!;
        var today = _time.Today;

        var upcomingQuery = _bookings.WithDetails(_db.Bookings)
            .Where(b => b.UserId == user.Id && b.Date >= today && b.Status != BookingStatus.Cancelled);
        var upcoming = await upcomingQuery.OrderBy(b => b.Date).Take(5).ToListAsync();

        // Офис за картата "Заетост днес": офисът на любимия етаж, иначе първият активен офис
        Office? office = null;
        if (user.FavoriteFloorId is not null)
            office = await _db.Floors.Where(f => f.Id == user.FavoriteFloorId).Select(f => f.Office).FirstOrDefaultAsync();
        office ??= await _db.Offices.Where(o => o.IsActive).OrderBy(o => o.Id).FirstOrDefaultAsync();

        var vm = new DashboardVm
        {
            User = user,
            Today = today,
            Now = _time.Now,
            ActiveCount = await upcomingQuery.CountAsync(),
            UpcomingTotal = await upcomingQuery.CountAsync(),
            Upcoming = upcoming,
            NextBooking = upcoming.FirstOrDefault(),
            TodayBooking = await _bookings.WithDetails(_db.Bookings)
                .Where(b => b.UserId == user.Id && b.Date == today)
                .OrderBy(b => b.Status == BookingStatus.Cancelled).ThenByDescending(b => b.Id)
                .FirstOrDefaultAsync(),
            FavoriteDesk = await _bookings.FavoriteDeskAsync(user),
            Office = office,
            OfficeToday = office is null ? new OccupancyInfo(0, 0, 0) : await _bookings.OccupancyAsync(today, officeId: office.Id)
        };
        return View(vm);
    }

    [AllowAnonymous]
    public IActionResult Error() => View("Status", 500);

    [AllowAnonymous]
    [Route("Home/Status/{code:int}")]
    public IActionResult Status(int code) => View("Status", code);
}
