using System.Net;
using System.Text.RegularExpressions;
using A1DeskBooking.Web.Data;
using A1DeskBooking.Web.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace A1DeskBooking.Tests;

public sealed class AppFactory : WebApplicationFactory<Program>
{
    public string DbPath { get; } = Path.Combine(Path.GetTempPath(), $"a1web_{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", $"Data Source={DbPath}");
        builder.UseSetting("Jobs:AutoCancelEnabled", "false");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        foreach (var f in new[] { DbPath, DbPath + "-wal", DbPath + "-shm" })
            try { File.Delete(f); } catch { }
    }
}

public class WebTests : IClassFixture<AppFactory>
{
    private readonly AppFactory _f;
    public WebTests(AppFactory f) => _f = f;

    private HttpClient Client() => _f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    private static async Task<string> Token(HttpClient c, string url)
    {
        var html = await c.GetStringAsync(url);
        return Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
    }

    private static async Task<HttpResponseMessage> Login(HttpClient c, string email, string password)
    {
        var t = await Token(c, "/Account/Login");
        return await c.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email, ["Password"] = password, ["__RequestVerificationToken"] = t
        }));
    }

    [Fact]
    public async Task Anonymous_is_redirected_to_login()
    {
        var r = await Client().GetAsync("/MyBookings");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Contains("/Account/Login", r.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Wrong_password_shows_error_and_correct_one_logs_in_and_out()
    {
        var c = Client();
        var bad = await Login(c, "maria.petrova@a1desk.test", "Greshna123");
        Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
        Assert.Contains("Грешен имейл или парола", await bad.Content.ReadAsStringAsync());

        var ok = await Login(c, "maria.petrova@a1desk.test", "Parola123!");
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/")).StatusCode);

        var t = await Token(c, "/");
        var lo = await c.PostAsync("/Account/Logout", new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = t }));
        Assert.Equal(HttpStatusCode.Redirect, lo.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await c.GetAsync("/")).StatusCode);
    }

    [Theory]
    [InlineData("elena.todorova@a1desk.test", "очаква одобрение")]
    [InlineData("petar.stoyanov@a1desk.test", "блокиран")]
    public async Task Pending_and_blocked_users_cannot_log_in(string email, string message)
    {
        var r = await Login(Client(), email, "Parola123!");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains(message, await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Employee_cannot_open_admin_or_run_admin_actions()
    {
        var c = Client();
        await Login(c, "maria.petrova@a1desk.test", "Parola123!");
        var page = await c.GetAsync("/Admin");
        Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
        Assert.Contains("AccessDenied", page.Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.Redirect, (await c.GetAsync("/Admin/ExportCsv?from=2026-01-01&to=2026-12-31")).StatusCode);

        string targetId;
        using (var scope = _f.Services.CreateScope())
            targetId = (await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.FirstAsync(u => u.Email == "georgi.georgiev@a1desk.test")).Id;

        var t = await Token(c, "/");
        var post = await c.PostAsync("/Admin/SetStatus", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["id"] = targetId, ["op"] = "block", ["__RequestVerificationToken"] = t
        }));
        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);
        Assert.Contains("AccessDenied", post.Headers.Location!.ToString());
        using var scope2 = _f.Services.CreateScope();
        Assert.Equal(UserStatus.Active, (await scope2.ServiceProvider.GetRequiredService<AppDbContext>().Users.FirstAsync(u => u.Id == targetId)).Status);
    }

    [Fact]
    public async Task Employee_cannot_see_or_change_someone_elses_booking()
    {
        int foreignId;
        using (var scope = _f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            foreignId = await db.Bookings.Where(b => b.User.Email != "maria.petrova@a1desk.test").Select(b => b.Id).FirstAsync();
        }
        var c = Client();
        await Login(c, "maria.petrova@a1desk.test", "Parola123!");
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/Booking/View/{foreignId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/Booking/Ics/{foreignId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/Booking/Edit/{foreignId}")).StatusCode);
        var t = await Token(c, "/");
        var r = await c.PostAsync($"/Booking/Cancel/{foreignId}", new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = t }));
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Full_booking_flow_creates_one_booking_and_refresh_does_not_duplicate()
    {
        var c = Client();
        await Login(c, "georgi.georgiev@a1desk.test", "Parola123!");

        // Намираме дата без резервация на Георги и свободно бюро
        int deskId; DateOnly date; string userId;
        using (var scope = _f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            userId = (await db.Users.FirstAsync(u => u.Email == "georgi.georgiev@a1desk.test")).Id;
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, A1DeskBooking.Web.Services.SofiaTime.Zone));
            date = Enumerable.Range(20, 10).Select(i => today.AddDays(i)).First(d => d.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday
                && !db.Bookings.Any(b => b.UserId == userId && b.Date == d && b.Status != BookingStatus.Cancelled));
            var taken = await db.Bookings.Where(b => b.Date == date && b.Status != BookingStatus.Cancelled).Select(b => b.DeskId).ToListAsync();
            deskId = await db.Desks.Where(d => d.IsAvailable && d.Zone.Floor.Office.ShortName == "София ЦО" && !taken.Contains(d.Id)).Select(d => d.Id).FirstAsync();
        }

        var iso = date.ToString("yyyy-MM-dd");
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync($"/Booking/Map?date={iso}")).StatusCode);
        var details = await c.GetStringAsync($"/Booking/Details?date={iso}&deskId={deskId}");
        var token = Regex.Match(details, "name=\"RequestToken\" value=\"([^\"]+)\"").Groups[1].Value;
        var af = Regex.Match(details, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var form = new Dictionary<string, string> { ["DeskId"] = deskId.ToString(), ["Date"] = iso, ["RequestToken"] = token, ["__RequestVerificationToken"] = af };

        var r1 = await c.PostAsync("/Booking/Confirm", new FormUrlEncodedContent(form));
        var r2 = await c.PostAsync("/Booking/Confirm", new FormUrlEncodedContent(form)); // двойно изпращане
        Assert.Equal(HttpStatusCode.Redirect, r1.StatusCode);
        Assert.Equal(r1.Headers.Location, r2.Headers.Location);
        Assert.Contains("/Booking/Success/", r1.Headers.Location!.ToString());

        var success = await c.GetAsync(r1.Headers.Location);
        var again = await c.GetAsync(r1.Headers.Location); // обновяване на страницата
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Contains("Успешна резервация", await success.Content.ReadAsStringAsync());

        using var check = _f.Services.CreateScope();
        var db2 = check.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db2.Bookings.CountAsync(b => b.UserId == userId && b.Date == date));

        var id = r1.Headers.Location!.ToString().Split('/').Last().Split('?')[0];
        var ics = await c.GetAsync($"/Booking/Ics/{id}");
        Assert.Equal("text/calendar", ics.Content.Headers.ContentType!.MediaType);
        Assert.Contains("BEGIN:VEVENT", await ics.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Admin_can_export_csv()
    {
        var c = Client();
        await Login(c, "ivan.ivanov@a1desk.test", "Admin123!");
        var r = await c.GetAsync("/Admin/ExportCsv?from=2026-10-01&to=2027-01-31");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("text/csv", r.Content.Headers.ContentType!.MediaType);
        var text = await r.Content.ReadAsStringAsync();
        Assert.Contains("Номер;Дата;Начало", text);
        foreach (var p in new[] { "/Admin", "/Admin/Office", "/Admin/Logs", "/Admin/Export", "/Profile", "/MyBookings", "/Booking/New", "/Booking/Map" })
            Assert.Equal(HttpStatusCode.OK, (await c.GetAsync(p)).StatusCode);
    }
}
