using System.Globalization;
using System.Security.Claims;
using A1DeskBooking.Web.Models;
using Microsoft.AspNetCore.Identity;

namespace A1DeskBooking.Web.Infrastructure;

/// <summary>
/// При всяка заявка проверява, че профилът още съществува, е активен и печатът за сигурност не е сменен
/// (блокиране, смяна на роля или парола прекратяват сесията незабавно).
/// </summary>
public class ActiveUserMiddleware
{
    private readonly RequestDelegate _next;
    public ActiveUserMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext ctx, UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn)
    {
        if (ctx.User.Identity?.IsAuthenticated == true)
        {
            var user = await users.GetUserAsync(ctx.User);
            var stampClaim = ctx.User.FindFirstValue(new ClaimsIdentityOptions().SecurityStampClaimType);
            var reason = user is null ? "inactive"
                : user.Status == UserStatus.Blocked ? "blocked"
                : user.Status != UserStatus.Active ? "pending"
                : stampClaim is not null && stampClaim != user.SecurityStamp ? "expired"
                : null;

            if (reason is not null)
            {
                await signIn.SignOutAsync();
                ctx.Response.Redirect($"/Account/Login?reason={reason}");
                return;
            }
            ctx.Items["CurrentUser"] = user;
        }
        await _next(ctx);
    }
}

public static class UserExtensions
{
    public static string Id(this ClaimsPrincipal p) => p.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
    public static ApplicationUser? CurrentUser(this HttpContext ctx) => ctx.Items["CurrentUser"] as ApplicationUser;
}

public static class Fmt
{
    private static readonly CultureInfo Bg = new("bg-BG");

    public static string Date(DateOnly d) => d.ToString("dd.MM.yyyy", Bg);
    public static string DateLong(DateOnly d) => $"{d:dd.MM.yyyy} ({Capital(Bg.DateTimeFormat.GetDayName(d.DayOfWeek))})";
    public static string DayName(DateOnly d) => Capital(Bg.DateTimeFormat.GetDayName(d.DayOfWeek));
    public static string Time(TimeOnly t) => t.ToString("HH:mm", Bg);
    public static string Range(TimeOnly a, TimeOnly b) => $"{Time(a)} – {Time(b)}";
    public static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Relative(DateOnly d, DateOnly today) =>
        d == today ? "днес" : d == today.AddDays(1) ? "утре" : $"{DayName(d).ToLower(Bg)}, {Date(d)}";

    public static string Ago(DateTime utc, DateTime nowUtc)
    {
        var span = nowUtc - utc;
        if (span.TotalMinutes < 1) return "току-що";
        if (span.TotalMinutes < 60) return $"преди {(int)span.TotalMinutes} мин.";
        if (span.TotalHours < 24) return $"преди {(int)span.TotalHours} ч.";
        if (span.TotalDays < 2) return "преди 1 ден";
        if (span.TotalDays < 30) return $"преди {(int)span.TotalDays} дни";
        return Services.SofiaTime.ToLocal(utc).ToString("dd.MM.yyyy", Bg);
    }

    private static string Capital(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0], Bg) + s[1..];
}

public class BulgarianIdentityErrorDescriber : IdentityErrorDescriber
{
    public override IdentityError PasswordTooShort(int length) => new() { Code = nameof(PasswordTooShort), Description = $"Паролата трябва да е поне {length} символа." };
    public override IdentityError PasswordRequiresDigit() => new() { Code = nameof(PasswordRequiresDigit), Description = "Паролата трябва да съдържа поне една цифра." };
    public override IdentityError PasswordRequiresUpper() => new() { Code = nameof(PasswordRequiresUpper), Description = "Паролата трябва да съдържа поне една главна буква." };
    public override IdentityError PasswordRequiresLower() => new() { Code = nameof(PasswordRequiresLower), Description = "Паролата трябва да съдържа поне една малка буква." };
    public override IdentityError PasswordMismatch() => new() { Code = nameof(PasswordMismatch), Description = "Текущата парола е грешна." };
    public override IdentityError DuplicateEmail(string email) => new() { Code = nameof(DuplicateEmail), Description = $"Имейлът {email} вече се използва." };
    public override IdentityError DuplicateUserName(string userName) => new() { Code = nameof(DuplicateUserName), Description = $"Имейлът {userName} вече се използва." };
    public override IdentityError InvalidEmail(string? email) => new() { Code = nameof(InvalidEmail), Description = "Невалиден имейл адрес." };
    public override IdentityError InvalidUserName(string? userName) => new() { Code = nameof(InvalidUserName), Description = "Невалиден имейл адрес." };
    public override IdentityError DefaultError() => new() { Code = nameof(DefaultError), Description = "Възникна грешка. Опитайте отново." };
}
