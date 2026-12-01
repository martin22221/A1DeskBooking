using A1DeskBooking.Web.Data;
using A1DeskBooking.Web.Infrastructure;
using A1DeskBooking.Web.Models;
using A1DeskBooking.Web.Services;
using A1DeskBooking.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace A1DeskBooking.Web.Controllers;

/// <summary>Достъпно само за администратори – проверява се на сървъра за всяко действие.</summary>
[Authorize(Roles = RoleNames.Admin)]
public class AdminController : Controller
{
    private const int UsersPageSize = 8;
    private readonly AppDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly BookingService _svc;
    private readonly AuditService _audit;
    private readonly SofiaTime _time;

    public AdminController(AppDbContext db, UserManager<ApplicationUser> users, BookingService svc, AuditService audit, SofiaTime time)
    {
        _db = db;
        _users = users;
        _svc = svc;
        _audit = audit;
        _time = time;
    }

    private ApplicationUser Me => HttpContext.CurrentUser()!;

    public async Task<IActionResult> Index(string? q, string? status, string? role, int page = 1, int? floorId = null)
    {
        var today = _time.Today;
        var adminIds = (await _users.GetUsersInRoleAsync(RoleNames.Admin)).Select(u => u.Id).ToHashSet();

        var users = _db.Users.AsQueryable();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var t = q.Trim();
            users = users.Where(u => u.FullName.Contains(t) || u.Email!.Contains(t) || u.Department.Contains(t));
        }
        users = status switch
        {
            "active" => users.Where(u => u.Status == UserStatus.Active),
            "pending" => users.Where(u => u.Status == UserStatus.Pending),
            "blocked" => users.Where(u => u.Status == UserStatus.Blocked),
            "rejected" => users.Where(u => u.Status == UserStatus.Rejected),
            _ => users
        };
        if (role == "admin") users = users.Where(u => adminIds.Contains(u.Id));
        else if (role == "employee") users = users.Where(u => !adminIds.Contains(u.Id));

        var usersTotal = await users.CountAsync();
        var pages = Math.Max(1, (int)Math.Ceiling(usersTotal / (double)UsersPageSize));
        page = Math.Clamp(page, 1, pages);
        var userList = await users.OrderBy(u => u.Status == UserStatus.Pending ? 0 : 1).ThenBy(u => u.FullName)
            .Skip((page - 1) * UsersPageSize).Take(UsersPageSize).ToListAsync();

        var offices = await _svc.OfficeOptionsAsync(includeInactive: true);
        var floorIdResolved = floorId ?? Me.FavoriteFloorId ?? offices.SelectMany(o => o.Floors).Select(f => (int?)f.Id).FirstOrDefault();
        var floor = await _db.Floors.Include(f => f.Office).Include(f => f.Zones).ThenInclude(z => z.Desks)
            .Include(f => f.Zones).ThenInclude(z => z.Features)
            .FirstOrDefaultAsync(f => f.Id == floorIdResolved)
            ?? await _db.Floors.Include(f => f.Office).Include(f => f.Zones).ThenInclude(z => z.Desks)
                .Include(f => f.Zones).ThenInclude(z => z.Features).FirstAsync();

        var occupiedToday = await _db.Bookings.Where(b => b.Date == today && b.Status != BookingStatus.Cancelled)
            .Select(b => new { b.DeskId, b.Status }).ToListAsync();
        var occSet = occupiedToday.Select(o => o.DeskId).ToHashSet();

        var vm = new AdminDashboardVm
        {
            Now = _time.Now,
            TotalDesks = await _db.Desks.CountAsync(),
            UnavailableDesks = await _db.Desks.CountAsync(d => !d.IsAvailable),
            OccupiedToday = occupiedToday.Count,
            CheckedInToday = occupiedToday.Count(o => o.Status == BookingStatus.CheckedIn),
            ActiveUsers = await _db.Users.CountAsync(u => u.Status == UserStatus.Active),
            PendingUsers = await _db.Users.CountAsync(u => u.Status == UserStatus.Pending),
            Offices = offices,
            Floor = floor,
            Zones = floor.Zones.OrderBy(z => z.Code).Select(z => new ZoneOccupancy(z, z.Desks.Count,
                z.Desks.Count(d => d.IsAvailable && occSet.Contains(d.Id)), z.Desks.Count(d => !d.IsAvailable),
                z.Desks.OrderBy(d => d.Row).ThenBy(d => d.Col).Select(d => new DeskCell(d,
                    !d.IsAvailable ? DeskState.Unavailable : occSet.Contains(d.Id) ? DeskState.Occupied : DeskState.Free)).ToList())).ToList(),
            Events = await _db.AuditEntries.Where(a => a.Category != AuditCategory.Auth || a.Action == "Нова регистрация" || a.Level != AuditLevel.Info)
                .OrderByDescending(a => a.TimestampUtc).Take(6).ToListAsync(),
            AutoCancelJob = await _db.SystemJobs.FirstOrDefaultAsync(j => j.Key == BookingService.AutoCancelJobKey),
            Users = userList.Select(u => new UserRow(u, adminIds.Contains(u.Id))).ToList(),
            Search = q, StatusFilter = status, RoleFilter = role, Page = page, PageSize = UsersPageSize, UsersTotal = usersTotal
        };
        return View(vm);
    }

    // ================= Потребители =================
    [HttpGet]
    public async Task<IActionResult> EditUser(string id)
    {
        var u = await _users.FindByIdAsync(id);
        if (u is null) return NotFound();
        var today = _time.Today;
        return View(new EditUserVm
        {
            Id = u.Id, FullName = u.FullName, Email = u.Email ?? "", Department = u.Department, Phone = u.PhoneNumber,
            IsAdmin = await _users.IsInRoleAsync(u, RoleNames.Admin), Status = u.Status,
            FutureBookings = await _db.Bookings.CountAsync(b => b.UserId == u.Id && b.Date >= today && b.Status != BookingStatus.Cancelled),
            RecentBookings = await _svc.WithDetails(_db.Bookings).Where(b => b.UserId == u.Id).OrderByDescending(b => b.Date).Take(8).ToListAsync()
        });
    }

    [HttpPost]
    public async Task<IActionResult> EditUser(EditUserVm vm)
    {
        var u = await _users.FindByIdAsync(vm.Id);
        if (u is null) return NotFound();
        var email = vm.Email.Trim();
        if (!string.Equals(email, u.Email, StringComparison.OrdinalIgnoreCase) && await _users.FindByEmailAsync(email) is not null)
            ModelState.AddModelError(nameof(vm.Email), "Този имейл вече се използва.");
        if (u.Id == Me.Id && !vm.IsAdmin)
            ModelState.AddModelError(nameof(vm.IsAdmin), "Не можете да премахнете собствените си администраторски права.");
        if (!ModelState.IsValid)
        {
            vm.Status = u.Status;
            vm.RecentBookings = await _svc.WithDetails(_db.Bookings).Where(b => b.UserId == u.Id).OrderByDescending(b => b.Date).Take(8).ToListAsync();
            return View(vm);
        }

        var changes = new List<string>();
        if (u.FullName != vm.FullName.Trim()) changes.Add($"име: {u.FullName} → {vm.FullName.Trim()}");
        if (!string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase)) changes.Add($"имейл: {u.Email} → {email}");
        if (u.Department != vm.Department.Trim()) changes.Add($"отдел: {u.Department} → {vm.Department.Trim()}");
        u.FullName = vm.FullName.Trim();
        u.Email = email;
        u.UserName = email;
        u.Department = vm.Department.Trim();
        u.PhoneNumber = string.IsNullOrWhiteSpace(vm.Phone) ? null : vm.Phone.Trim();
        var res = await _users.UpdateAsync(u);
        if (!res.Succeeded)
        {
            foreach (var e in res.Errors) ModelState.AddModelError("", e.Description);
            return View(vm);
        }

        var wasAdmin = await _users.IsInRoleAsync(u, RoleNames.Admin);
        if (wasAdmin != vm.IsAdmin)
        {
            if (vm.IsAdmin) await _users.AddToRoleAsync(u, RoleNames.Admin);
            else await _users.RemoveFromRoleAsync(u, RoleNames.Admin);
            await _users.UpdateSecurityStampAsync(u); // прекратява текущите сесии, за да влезе в сила новата роля
            changes.Add(vm.IsAdmin ? "добавена роля Администратор" : "премахната роля Администратор");
        }

        await _audit.LogAsync(AuditCategory.Admin, "Редакция на потребител",
            $"{u.FullName} ({u.Email}): {(changes.Count == 0 ? "без съществени промени" : string.Join("; ", changes))}", Me.Id, Me.FullName);
        TempData["Success"] = $"Данните на {u.FullName} са записани.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> SetStatus(string id, string op, string? returnUrl)
    {
        var u = await _users.FindByIdAsync(id);
        if (u is null) return NotFound();
        if (u.Id == Me.Id)
        {
            TempData["Error"] = "Не можете да променяте статуса на собствения си профил.";
            return Back(returnUrl);
        }

        var today = _time.Today;
        string message;
        switch (op)
        {
            case "approve" when u.Status == UserStatus.Pending:
                u.Status = UserStatus.Active;
                message = $"Профилът на {u.FullName} е одобрен.";
                break;
            case "reject" when u.Status == UserStatus.Pending:
                u.Status = UserStatus.Rejected;
                message = $"Регистрацията на {u.FullName} е отхвърлена.";
                break;
            case "block" when u.Status == UserStatus.Active:
                u.Status = UserStatus.Blocked;
                var future = await _db.Bookings.Where(b => b.UserId == u.Id && b.Date >= today && b.Status == BookingStatus.Confirmed).ToListAsync();
                foreach (var b in future)
                {
                    b.Status = BookingStatus.Cancelled;
                    b.CancelReason = CancelReason.UserBlocked;
                    b.CancelledAtUtc = _time.UtcNow;
                }
                message = $"Профилът на {u.FullName} е блокиран." + (future.Count > 0 ? $" Анулирани предстоящи резервации: {future.Count}." : "");
                break;
            case "unblock" when u.Status is UserStatus.Blocked or UserStatus.Rejected:
                u.Status = UserStatus.Active;
                message = $"Профилът на {u.FullName} е активиран.";
                break;
            default:
                TempData["Error"] = "Действието не е допустимо за текущия статус на профила.";
                return Back(returnUrl);
        }

        await _db.SaveChangesAsync();
        await _users.UpdateSecurityStampAsync(u); // активните сесии на блокиран потребител се прекратяват
        await _audit.LogAsync(AuditCategory.Admin, op switch
        {
            "approve" => "Одобрен профил", "reject" => "Отхвърлена регистрация", "block" => "Блокиран профил", _ => "Активиран профил"
        }, $"{u.FullName} ({u.Email})", Me.Id, Me.FullName, op == "block" ? AuditLevel.Warning : AuditLevel.Info);
        TempData["Success"] = message;
        return Back(returnUrl);
    }

    // ================= Логове =================
    public async Task<IActionResult> Logs(AuditCategory? category, string? q, int page = 1)
    {
        const int size = 25;
        var query = _db.AuditEntries.AsQueryable();
        if (category is not null) query = query.Where(a => a.Category == category);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var t = q.Trim();
            query = query.Where(a => a.Action.Contains(t) || a.Details.Contains(t) || a.ActorName.Contains(t));
        }
        var total = await query.CountAsync();
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling(total / (double)size)));
        return View(new LogsVm
        {
            Items = await query.OrderByDescending(a => a.TimestampUtc).ThenByDescending(a => a.Id).Skip((page - 1) * size).Take(size).ToListAsync(),
            Category = category, Search = q, Page = page, PageSize = size, Total = total, NowUtc = _time.UtcNow
        });
    }

    [HttpPost]
    public async Task<IActionResult> RunAutoCancel()
    {
        var count = await _svc.AutoCancelExpiredAsync();
        await _audit.LogAsync(AuditCategory.Admin, "Ръчно изпълнение на автоматичното освобождаване", $"Резултат: {count} анулирани", Me.Id, Me.FullName);
        TempData["Success"] = count == 0 ? "Процесът е изпълнен – няма резервации за анулиране." : $"Процесът е изпълнен – анулирани {count} резервации.";
        return RedirectToAction(nameof(Index));
    }

    // ================= Справка (CSV) =================
    [HttpGet]
    public async Task<IActionResult> Export(DateOnly? from, DateOnly? to, int? officeId, bool includeCancelled = true)
    {
        var today = _time.Today;
        var vm = new ExportVm
        {
            From = from ?? new DateOnly(today.Year, today.Month, 1),
            To = to ?? new DateOnly(today.Year, today.Month, 1).AddMonths(1).AddDays(-1),
            OfficeId = officeId, IncludeCancelled = includeCancelled,
            Offices = await _svc.OfficeOptionsAsync(includeInactive: true)
        };
        vm.PreviewCount = await ExportQuery(vm.From, vm.To, officeId, includeCancelled).CountAsync();
        return View(vm);
    }

    [HttpGet]
    public async Task<IActionResult> ExportCsv(DateOnly from, DateOnly to, int? officeId, bool includeCancelled = true)
    {
        if (to < from || to.DayNumber - from.DayNumber > 366)
        {
            TempData["Error"] = "Невалиден период. Крайната дата трябва да е след началната, а периодът – до 366 дни.";
            return RedirectToAction(nameof(Export), new { from = Fmt.Iso(from), to = Fmt.Iso(to), officeId, includeCancelled });
        }
        var rows = await ExportQuery(from, to, officeId, includeCancelled).OrderBy(b => b.Date).ThenBy(b => b.Desk.Number).ToListAsync();
        await _audit.LogAsync(AuditCategory.Admin, "Експорт на справка", $"{Fmt.Date(from)} – {Fmt.Date(to)}, редове: {rows.Count}", Me.Id, Me.FullName);
        return File(CsvBuilder.Bookings(rows, from, to), "text/csv; charset=utf-8", $"rezervacii_{Fmt.Iso(from)}_{Fmt.Iso(to)}.csv");
    }

    private IQueryable<Booking> ExportQuery(DateOnly from, DateOnly to, int? officeId, bool includeCancelled)
    {
        var q = _svc.WithDetails(_db.Bookings).Where(b => b.Date >= from && b.Date <= to);
        if (officeId is not null) q = q.Where(b => b.Desk.Zone.Floor.OfficeId == officeId);
        if (!includeCancelled) q = q.Where(b => b.Status != BookingStatus.Cancelled);
        return q;
    }

    private IActionResult Back(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Index));
}
