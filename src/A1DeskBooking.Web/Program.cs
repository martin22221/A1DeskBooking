using System.Globalization;
using A1DeskBooking.Web.Data;
using A1DeskBooking.Web.Infrastructure;
using A1DeskBooking.Web.Models;
using A1DeskBooking.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.WebEncoders;
using System.Text.Encodings.Web;
using System.Text.Unicode;

var builder = WebApplication.CreateBuilder(args);

// ---------- База данни (SQLite файл, трайно съхранение) ----------
var connectionString = builder.Configuration.GetConnectionString("Default") ?? "Data Source=App_Data/a1desk.db";
var csb = new SqliteConnectionStringBuilder(connectionString);
if (!Path.IsPathRooted(csb.DataSource) && csb.DataSource != ":memory:")
{
    csb.DataSource = Path.Combine(builder.Environment.ContentRootPath, csb.DataSource);
    Directory.CreateDirectory(Path.GetDirectoryName(csb.DataSource)!);
}
csb.DefaultTimeout = 30;
builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite(csb.ToString()));

// ---------- Часовник (Europe/Sofia) ----------
var clockOverride = builder.Configuration["Clock:SofiaNowOverride"];
if (builder.Environment.IsDevelopment() && DateTime.TryParse(clockOverride, CultureInfo.InvariantCulture, DateTimeStyles.None, out var fakeLocal))
    builder.Services.AddSingleton<IClock>(new OffsetClock(TimeZoneInfo.ConvertTimeToUtc(fakeLocal, SofiaTime.Zone)));
else
    builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddSingleton<SofiaTime>();

// ---------- Идентичност: хеширане на пароли (PBKDF2), роли, заключване ----------
builder.Services
    .AddIdentity<ApplicationUser, IdentityRole>(o =>
    {
        o.User.RequireUniqueEmail = true;
        o.Password.RequiredLength = 8;
        o.Password.RequireDigit = true;
        o.Password.RequireUppercase = true;
        o.Password.RequireLowercase = true;
        o.Password.RequireNonAlphanumeric = false;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders()
    .AddErrorDescriber<BulgarianIdentityErrorDescriber>();

builder.Services.ConfigureApplicationCookie(o =>
{
    o.LoginPath = "/Account/Login";
    o.LogoutPath = "/Account/Logout";
    o.AccessDeniedPath = "/Account/AccessDenied";
    o.Cookie.Name = "A1DeskBooking.Auth";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.ExpireTimeSpan = TimeSpan.FromHours(10);
    o.SlidingExpiration = true;
});

builder.Services.AddAuthorization(o =>
{
    // По подразбиране всички страници изискват вход
    o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
});

builder.Services.AddControllersWithViews(o =>
{
    o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
});

// Кирилицата да се извежда като текст, а не като &#x...; ентитети
builder.Services.Configure<WebEncoderOptions>(o => o.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.All));

builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<BookingService>();
if (builder.Configuration.GetValue("Jobs:AutoCancelEnabled", true))
    builder.Services.AddHostedService<AutoCancelWorker>();

var app = builder.Build();

// ---------- Миграции и начални данни ----------
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
    await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
    if (app.Configuration.GetValue("Seed:Enabled", true))
        await DbSeeder.SeedAsync(scope.ServiceProvider);
}

var bg = new CultureInfo("bg-BG");
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture(bg),
    SupportedCultures = new[] { bg },
    SupportedUICultures = new[] { bg },
    RequestCultureProviders = new List<IRequestCultureProvider>()
});

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/Home/Status/{0}");

app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["X-Frame-Options"] = "DENY";
    ctx.Response.Headers["Referrer-Policy"] = "same-origin";
    await next();
});

app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseMiddleware<ActiveUserMiddleware>();
app.UseAuthorization();

app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");

app.Run();

public partial class Program;
