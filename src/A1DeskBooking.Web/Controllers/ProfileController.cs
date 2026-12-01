using A1DeskBooking.Web.Data;
using A1DeskBooking.Web.Infrastructure;
using A1DeskBooking.Web.Models;
using A1DeskBooking.Web.Services;
using A1DeskBooking.Web.ViewModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace A1DeskBooking.Web.Controllers;

public class ProfileController : Controller
{
    private readonly AppDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly SignInManager<ApplicationUser> _signIn;
    private readonly BookingService _svc;
    private readonly AuditService _audit;
    private readonly IConfiguration _config;

    public ProfileController(AppDbContext db, UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn,
        BookingService svc, AuditService audit, IConfiguration config)
    {
        _db = db;
        _users = users;
        _signIn = signIn;
        _svc = svc;
        _audit = audit;
        _config = config;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var u = HttpContext.CurrentUser()!;
        var vm = new ProfileVm
        {
            FullName = u.FullName, Email = u.Email ?? "", Phone = u.PhoneNumber, Department = u.Department,
            NotifyEmail = u.NotifyEmail, NotifyReminder = u.NotifyReminder, NotifyWeeklyReport = u.NotifyWeeklyReport, NotifyChanges = u.NotifyChanges,
            FavoriteFloorId = u.FavoriteFloorId, FavoriteZoneId = u.FavoriteZoneId, FavoriteDeskId = u.FavoriteDeskId
        };
        await FillLookupsAsync(vm);
        return View(vm);
    }

    private async Task FillLookupsAsync(ProfileVm vm)
    {
        vm.Offices = await _svc.OfficeOptionsAsync();
        vm.Desks = await _db.Desks.Where(d => d.IsAvailable).OrderBy(d => d.Number)
            .Select(d => new { d.Id, d.ZoneId, d.Number, d.HasMonitor, d.HasDockingUsbC, d.IsAdjustable, d.Title })
            .AsNoTracking().ToListAsync()
            .ContinueWith(t => t.Result.Select(d => new DeskOption(d.Id, d.ZoneId, d.Number,
                string.Join(", ", new[] { d.Title, d.HasMonitor ? "монитор" : null, d.HasDockingUsbC ? "USB-C док" : null, d.IsAdjustable ? "регулируемо" : null }
                    .Where(x => x is not null)))).ToList());
        vm.SmtpConfigured = _config.GetValue("Email:SmtpConfigured", false);
    }

    [HttpPost]
    public async Task<IActionResult> Save(ProfileVm vm)
    {
        ModelState.Remove("Password.CurrentPassword");
        ModelState.Remove("Password.NewPassword");
        ModelState.Remove("Password.ConfirmPassword");
        var user = await _users.FindByIdAsync(User.Id());
        if (user is null) return NotFound();

        // Проверка на консистентността на предпочитанията (етаж ⊃ зона ⊃ бюро)
        if (vm.FavoriteFloorId is not null && !await _db.Floors.AnyAsync(f => f.Id == vm.FavoriteFloorId))
            ModelState.AddModelError(nameof(vm.FavoriteFloorId), "Невалиден етаж.");
        if (vm.FavoriteZoneId is not null && !await _db.Zones.AnyAsync(z => z.Id == vm.FavoriteZoneId && (vm.FavoriteFloorId == null || z.FloorId == vm.FavoriteFloorId)))
            ModelState.AddModelError(nameof(vm.FavoriteZoneId), "Зоната не е от избрания етаж.");
        if (vm.FavoriteDeskId is not null && !await _db.Desks.AnyAsync(d => d.Id == vm.FavoriteDeskId && (vm.FavoriteZoneId == null || d.ZoneId == vm.FavoriteZoneId)
                && (vm.FavoriteFloorId == null || d.Zone.FloorId == vm.FavoriteFloorId)))
            ModelState.AddModelError(nameof(vm.FavoriteDeskId), "Бюрото не е от избраната зона.");

        var email = vm.Email.Trim();
        if (!string.Equals(email, user.Email, StringComparison.OrdinalIgnoreCase) && await _users.FindByEmailAsync(email) is not null)
            ModelState.AddModelError(nameof(vm.Email), "Този имейл вече се използва от друг профил.");

        if (!ModelState.IsValid)
        {
            vm.Department = user.Department;
            await FillLookupsAsync(vm);
            TempData["Error"] = "Промените не са записани. Проверете маркираните полета.";
            return View("Index", vm);
        }

        var emailChanged = !string.Equals(email, user.Email, StringComparison.OrdinalIgnoreCase);
        user.FullName = vm.FullName.Trim();
        user.PhoneNumber = string.IsNullOrWhiteSpace(vm.Phone) ? null : vm.Phone.Trim();
        user.NotifyEmail = vm.NotifyEmail;
        user.NotifyReminder = vm.NotifyReminder;
        user.NotifyWeeklyReport = vm.NotifyWeeklyReport;
        user.NotifyChanges = vm.NotifyChanges;
        user.FavoriteFloorId = vm.FavoriteFloorId;
        user.FavoriteZoneId = vm.FavoriteZoneId;
        user.FavoriteDeskId = vm.FavoriteDeskId;
        if (emailChanged)
        {
            user.Email = email;
            user.UserName = email;
        }

        var res = await _users.UpdateAsync(user);
        if (!res.Succeeded)
        {
            foreach (var e in res.Errors) ModelState.AddModelError("", e.Description);
            vm.Department = user.Department;
            await FillLookupsAsync(vm);
            TempData["Error"] = "Промените не са записани.";
            return View("Index", vm);
        }
        if (emailChanged) await _signIn.RefreshSignInAsync(user);

        await _audit.LogAsync(AuditCategory.Profile, "Профил обновен", emailChanged ? $"Нов имейл: {email}" : "Лични данни и предпочитания", user.Id, user.FullName);
        TempData["Success"] = "Промените са записани успешно.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> ChangePassword([Bind(Prefix = "Password")] ChangePasswordVm vm)
    {
        var user = await _users.FindByIdAsync(User.Id());
        if (user is null) return NotFound();
        if (!ModelState.IsValid)
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).Distinct());
            return Redirect(Url.Action(nameof(Index))! + "#security");
        }
        var res = await _users.ChangePasswordAsync(user, vm.CurrentPassword, vm.NewPassword);
        if (!res.Succeeded)
        {
            TempData["Error"] = "Паролата не е сменена: " + string.Join(" ", res.Errors.Select(e => e.Description));
            return Redirect(Url.Action(nameof(Index))! + "#security");
        }
        // Смяната на паролата сменя печата за сигурност – подновяваме текущата сесия, другите се прекратяват
        await _signIn.RefreshSignInAsync(user);
        await _audit.LogAsync(AuditCategory.Profile, "Смяна на парола", user.Email!, user.Id, user.FullName);
        TempData["Success"] = "Паролата е сменена успешно.";
        return Redirect(Url.Action(nameof(Index))! + "#security");
    }
}
