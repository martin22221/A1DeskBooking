using A1DeskBooking.Web.Data;
using A1DeskBooking.Web.Infrastructure;
using A1DeskBooking.Web.Models;
using A1DeskBooking.Web.Services;
using A1DeskBooking.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace A1DeskBooking.Web.Controllers;

public class AccountController : Controller
{
    private readonly SignInManager<ApplicationUser> _signIn;
    private readonly UserManager<ApplicationUser> _users;
    private readonly AuditService _audit;
    private readonly IClock _clock;

    public AccountController(SignInManager<ApplicationUser> signIn, UserManager<ApplicationUser> users, AuditService audit, IClock clock)
    {
        _signIn = signIn;
        _users = users;
        _audit = audit;
        _clock = clock;
    }

    [AllowAnonymous]
    [HttpGet]
    public IActionResult Login(string? returnUrl, string? reason)
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToAction("Index", "Home");
        ViewBag.Reason = reason switch
        {
            "blocked" => "Профилът ви е блокиран. Свържете се с администратор.",
            "pending" => "Профилът ви очаква одобрение от администратор.",
            "expired" => "Сесията ви беше прекратена поради промяна в профила. Моля, влезте отново.",
            "inactive" => "Профилът не е активен.",
            "logout" => null,
            _ => null
        };
        ViewBag.Info = reason == "logout" ? "Излязохте успешно от системата." : reason == "registered"
            ? "Регистрацията е изпратена. Ще можете да влезете след одобрение от администратор." : null;
        return View(new LoginVm { ReturnUrl = returnUrl });
    }

    [AllowAnonymous]
    [HttpPost]
    public async Task<IActionResult> Login(LoginVm vm)
    {
        if (!ModelState.IsValid) return View(vm);

        const string generic = "Грешен имейл или парола.";
        var user = await _users.FindByEmailAsync(vm.Email.Trim());
        if (user is null)
        {
            await _audit.LogAsync(AuditCategory.Auth, "Неуспешен вход", $"Непознат имейл: {vm.Email.Trim()}", null, "Анонимен", AuditLevel.Warning);
            ModelState.AddModelError("", generic);
            return View(vm);
        }

        // Паролата се проверява първо, за да не се разкрива състоянието на профила при грешна парола
        var result = await _signIn.CheckPasswordSignInAsync(user, vm.Password, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            ModelState.AddModelError("", "Профилът е временно заключен след няколко неуспешни опита. Опитайте отново след 5 минути.");
            await _audit.LogAsync(AuditCategory.Auth, "Заключен профил", user.Email!, user.Id, user.FullName, AuditLevel.Warning);
            return View(vm);
        }
        if (!result.Succeeded)
        {
            await _audit.LogAsync(AuditCategory.Auth, "Неуспешен вход", $"Грешна парола за {user.Email}", user.Id, user.FullName, AuditLevel.Warning);
            ModelState.AddModelError("", generic);
            return View(vm);
        }

        switch (user.Status)
        {
            case UserStatus.Pending:
                ModelState.AddModelError("", "Профилът ви все още очаква одобрение от администратор.");
                return View(vm);
            case UserStatus.Blocked:
                ModelState.AddModelError("", "Профилът ви е блокиран. Свържете се с администратор.");
                await _audit.LogAsync(AuditCategory.Auth, "Отказан вход", $"Блокиран профил: {user.Email}", user.Id, user.FullName, AuditLevel.Warning);
                return View(vm);
            case UserStatus.Rejected:
                ModelState.AddModelError("", "Заявката ви за регистрация е отхвърлена.");
                return View(vm);
        }

        await _signIn.SignInAsync(user, isPersistent: false);
        await _audit.LogAsync(AuditCategory.Auth, "Вход", user.Email!, user.Id, user.FullName);

        if (!string.IsNullOrEmpty(vm.ReturnUrl) && Url.IsLocalUrl(vm.ReturnUrl)) return LocalRedirect(vm.ReturnUrl);
        return RedirectToAction("Index", "Home");
    }

    [AllowAnonymous]
    [HttpGet]
    public IActionResult Register() => User.Identity?.IsAuthenticated == true ? RedirectToAction("Index", "Home") : View(new RegisterVm());

    [AllowAnonymous]
    [HttpPost]
    public async Task<IActionResult> Register(RegisterVm vm)
    {
        if (!ModelState.IsValid) return View(vm);
        var user = new ApplicationUser
        {
            UserName = vm.Email.Trim(), Email = vm.Email.Trim(), FullName = vm.FullName.Trim(), Department = vm.Department.Trim(),
            PhoneNumber = vm.Phone?.Trim(), Status = UserStatus.Pending, CreatedAtUtc = _clock.UtcNow
        };
        var res = await _users.CreateAsync(user, vm.Password);
        if (!res.Succeeded)
        {
            foreach (var e in res.Errors) ModelState.AddModelError("", e.Description);
            return View(vm);
        }
        await _users.AddToRoleAsync(user, RoleNames.Employee);
        await _audit.LogAsync(AuditCategory.Auth, "Нова регистрация", $"{user.Email} – очаква одобрение", user.Id, user.FullName);
        return RedirectToAction(nameof(Login), new { reason = "registered" });
    }

    [HttpPost]
    [Authorize]
    public async Task<IActionResult> Logout()
    {
        var u = HttpContext.CurrentUser();
        await _signIn.SignOutAsync();
        if (u is not null) await _audit.LogAsync(AuditCategory.Auth, "Изход", u.Email!, u.Id, u.FullName);
        return RedirectToAction(nameof(Login), new { reason = "logout" });
    }

    [AllowAnonymous]
    [HttpGet]
    public IActionResult AccessDenied() { Response.StatusCode = 403; return View(); }
}
