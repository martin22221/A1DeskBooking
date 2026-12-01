using A1DeskBooking.Web.Models;
using A1DeskBooking.Web.Services;
using Microsoft.EntityFrameworkCore;

namespace A1DeskBooking.Tests;

public class BookingServiceTests : IDisposable
{
    private readonly TestDb _t = new();
    public void Dispose() => _t.Dispose();

    private async Task<Booking> CreateOk(string user, int desk, DateOnly date)
    {
        var (svc, db) = _t.Service();
        await using var _ = db;
        var r = await svc.CreateAsync(user, desk, date, null, null);
        Assert.True(r.Success, r.Message);
        return r.Booking!;
    }

    [Fact]
    public async Task Creates_booking_with_office_hours()
    {
        var b = await CreateOk(TestDb.Alice, _t.DeskA, _t.Monday);
        Assert.Equal(BookingStatus.Confirmed, b.Status);
        Assert.Equal(new TimeOnly(9, 0), b.StartTime);
        Assert.Equal(new TimeOnly(18, 0), b.EndTime);
    }

    [Fact]
    public async Task Second_booking_for_same_user_and_date_is_rejected()
    {
        await CreateOk(TestDb.Alice, _t.DeskA, _t.Monday);
        var (svc, db) = _t.Service();
        await using var _ = db;
        var r = await svc.CreateAsync(TestDb.Alice, _t.DeskB, _t.Monday, null, null);
        Assert.False(r.Success);
        Assert.Contains("една резервация на ден", r.Message);
    }

    [Fact]
    public async Task Occupied_and_unavailable_desks_are_rejected()
    {
        await CreateOk(TestDb.Alice, _t.DeskA, _t.Monday);
        var (svc, db) = _t.Service();
        await using var _ = db;
        Assert.False((await svc.CreateAsync(TestDb.Bob, _t.DeskA, _t.Monday, null, null)).Success);
        Assert.False((await svc.CreateAsync(TestDb.Bob, _t.DeskBroken, _t.Monday, null, null)).Success);
    }

    [Fact]
    public async Task Past_and_too_far_dates_are_rejected_by_service()
    {
        var (svc, db) = _t.Service();
        await using var _ = db;
        var today = DateOnly.FromDateTime(SofiaTime.ToLocal(_t.Clock.UtcNow));
        Assert.False((await svc.CreateAsync(TestDb.Alice, _t.DeskA, today.AddDays(-1), null, null)).Success);
        Assert.False((await svc.CreateAsync(TestDb.Alice, _t.DeskA, today.AddDays(31), null, null)).Success);
    }

    [Fact]
    public async Task Same_request_token_does_not_create_duplicate()
    {
        var (svc, db) = _t.Service();
        await using var _ = db;
        var r1 = await svc.CreateAsync(TestDb.Alice, _t.DeskA, _t.Monday, null, "token-1");
        var r2 = await svc.CreateAsync(TestDb.Alice, _t.DeskA, _t.Monday, null, "token-1");
        Assert.True(r1.Success);
        Assert.True(r2.Success);
        Assert.Equal(r1.Booking!.Id, r2.Booking!.Id);
        Assert.Equal(1, await db.Bookings.CountAsync());
    }

    [Fact]
    public async Task Concurrent_requests_for_same_desk_produce_exactly_one_booking()
    {
        // 12 различни служители едновременно искат едно и също бюро
        await using (var db = _t.NewContext())
        {
            for (var i = 0; i < 12; i++)
                db.Users.Add(new ApplicationUser { Id = $"u{i}", UserName = $"u{i}@t.test", Email = $"u{i}@t.test", FullName = $"U{i}", Status = UserStatus.Active });
            await db.SaveChangesAsync();
        }

        var start = new TaskCompletionSource();
        var tasks = Enumerable.Range(0, 12).Select(i => Task.Run(async () =>
        {
            var (svc, db) = _t.Service();
            await using var _ = db;
            await start.Task;
            return await svc.CreateAsync($"u{i}", _t.DeskA, _t.Monday, null, null);
        })).ToList();
        start.SetResult();
        var results = await Task.WhenAll(tasks);

        Assert.Equal(1, results.Count(r => r.Success));
        await using var check = _t.NewContext();
        Assert.Equal(1, await check.Bookings.CountAsync(b => b.DeskId == _t.DeskA && b.Date == _t.Monday && b.Status != BookingStatus.Cancelled));
    }

    [Fact]
    public async Task Concurrent_requests_by_same_user_for_two_desks_produce_one_booking()
    {
        var start = new TaskCompletionSource();
        var tasks = new[] { _t.DeskA, _t.DeskB }.Select(desk => Task.Run(async () =>
        {
            var (svc, db) = _t.Service();
            await using var _ = db;
            await start.Task;
            return await svc.CreateAsync(TestDb.Alice, desk, _t.Monday, null, null);
        })).ToList();
        start.SetResult();
        var results = await Task.WhenAll(tasks);
        Assert.Equal(1, results.Count(r => r.Success));
    }

    [Fact]
    public async Task Change_to_occupied_desk_keeps_old_booking()
    {
        var mine = await CreateOk(TestDb.Alice, _t.DeskA, _t.Monday);
        await CreateOk(TestDb.Bob, _t.DeskB, _t.Monday);
        var (svc, db) = _t.Service();
        await using var _ = db;
        var r = await svc.ChangeAsync(TestDb.Alice, mine.Id, _t.DeskB, _t.Monday, null);
        Assert.False(r.Success);
        Assert.Contains("Старата резервация е запазена", r.Message);
        await using var check = _t.NewContext();
        var stored = await check.Bookings.SingleAsync(b => b.Id == mine.Id);
        Assert.Equal(_t.DeskA, stored.DeskId);
        Assert.Equal(BookingStatus.Confirmed, stored.Status);
    }

    [Fact]
    public async Task Change_to_free_desk_and_new_date_succeeds()
    {
        var mine = await CreateOk(TestDb.Alice, _t.DeskA, _t.Monday);
        var (svc, db) = _t.Service();
        await using var _ = db;
        var r = await svc.ChangeAsync(TestDb.Alice, mine.Id, _t.DeskB, _t.Monday.AddDays(1), "нова");
        Assert.True(r.Success, r.Message);
        await using var check = _t.NewContext();
        var stored = await check.Bookings.SingleAsync();
        Assert.Equal((_t.DeskB, _t.Monday.AddDays(1)), (stored.DeskId, stored.Date));
    }

    [Fact]
    public async Task Cancel_keeps_history_and_frees_desk()
    {
        var mine = await CreateOk(TestDb.Alice, _t.DeskA, _t.Monday);
        var (svc, db) = _t.Service();
        await using var _ = db;
        Assert.True((await svc.CancelAsync(TestDb.Alice, mine.Id)).Success);
        var stored = await db.Bookings.AsNoTracking().SingleAsync();
        Assert.Equal(BookingStatus.Cancelled, stored.Status);
        Assert.Equal(CancelReason.ByUser, stored.CancelReason);
        // мястото е свободно отново
        Assert.True((await svc.CreateAsync(TestDb.Bob, _t.DeskA, _t.Monday, null, null)).Success);
    }

    [Fact]
    public async Task Cancel_and_change_are_rejected_less_than_two_hours_before_start()
    {
        var mine = await CreateOk(TestDb.Alice, _t.DeskA, _t.Monday);
        _t.Clock.SetSofia(_t.Monday, 7, 30);
        var (svc, db) = _t.Service();
        await using var _ = db;
        Assert.False((await svc.CancelAsync(TestDb.Alice, mine.Id)).Success);
        Assert.False((await svc.ChangeAsync(TestDb.Alice, mine.Id, _t.DeskB, _t.Monday, null)).Success);
    }

    [Fact]
    public async Task Other_users_booking_cannot_be_cancelled_or_checked_in()
    {
        var mine = await CreateOk(TestDb.Alice, _t.DeskA, _t.Monday);
        _t.Clock.SetSofia(_t.Monday, 8);
        var (svc, db) = _t.Service();
        await using var _ = db;
        Assert.False((await svc.CancelAsync(TestDb.Bob, mine.Id)).Success);
        Assert.False((await svc.CheckInAsync(TestDb.Bob, mine.Id)).Success);
        Assert.Null(await svc.GetOwnAsync(TestDb.Bob, mine.Id));
    }

    [Theory]
    [InlineData(6, 59, false)]
    [InlineData(7, 0, true)]
    [InlineData(9, 59, true)]
    [InlineData(10, 0, false)]
    public async Task Check_in_respects_window(int h, int m, bool ok)
    {
        var mine = await CreateOk(TestDb.Alice, _t.DeskA, _t.Monday);
        _t.Clock.SetSofia(_t.Monday, h, m);
        var (svc, db) = _t.Service();
        await using var _ = db;
        var r = await svc.CheckInAsync(TestDb.Alice, mine.Id);
        Assert.Equal(ok, r.Success);
        var stored = await db.Bookings.AsNoTracking().SingleAsync();
        Assert.Equal(ok ? BookingStatus.CheckedIn : BookingStatus.Confirmed, stored.Status);
    }

    [Fact]
    public async Task Repeated_check_in_is_idempotent()
    {
        var mine = await CreateOk(TestDb.Alice, _t.DeskA, _t.Monday);
        _t.Clock.SetSofia(_t.Monday, 8, 15);
        var (svc, db) = _t.Service();
        await using var _ = db;
        Assert.True((await svc.CheckInAsync(TestDb.Alice, mine.Id)).Success);
        var first = (await db.Bookings.AsNoTracking().SingleAsync()).CheckedInAtUtc;
        _t.Clock.SetSofia(_t.Monday, 8, 40);
        var again = await svc.CheckInAsync(TestDb.Alice, mine.Id);
        Assert.True(again.Success);
        Assert.Contains("Вече сте чекирани", again.Message);
        Assert.Equal(first, (await db.Bookings.AsNoTracking().SingleAsync()).CheckedInAtUtc);
        Assert.Equal(1, await db.AuditEntries.CountAsync(a => a.Action == "Чекиране"));
    }

    [Fact]
    public async Task Auto_cancel_runs_at_10_is_idempotent_and_keeps_checked_in()
    {
        var alice = await CreateOk(TestDb.Alice, _t.DeskA, _t.Monday);
        var bob = await CreateOk(TestDb.Bob, _t.DeskB, _t.Monday);
        _t.Clock.SetSofia(_t.Monday, 8);
        var (svc, db) = _t.Service();
        await using var _ = db;
        Assert.True((await svc.CheckInAsync(TestDb.Bob, bob.Id)).Success);

        _t.Clock.SetSofia(_t.Monday, 9, 59);
        Assert.Equal(0, await svc.AutoCancelExpiredAsync());

        _t.Clock.SetSofia(_t.Monday, 10, 0);
        Assert.Equal(1, await svc.AutoCancelExpiredAsync());
        Assert.Equal(0, await svc.AutoCancelExpiredAsync()); // повторно изпълнение – без промени

        var a = await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == alice.Id);
        var b2 = await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == bob.Id);
        Assert.Equal((BookingStatus.Cancelled, CancelReason.NoCheckIn), (a.Status, a.CancelReason));
        Assert.Equal(BookingStatus.CheckedIn, b2.Status);
        Assert.Equal(1, await db.AuditEntries.CountAsync(e => e.Action == "Автоматично освобождаване"));

        // чекиране след анулиране не е възможно и не създава противоречиво състояние
        Assert.False((await svc.CheckInAsync(TestDb.Alice, alice.Id)).Success);
    }

    [Fact]
    public async Task Auto_cancel_catches_up_missed_days_after_downtime()
    {
        var b1 = await CreateOk(TestDb.Alice, _t.DeskA, _t.Monday);
        var b2 = await CreateOk(TestDb.Alice, _t.DeskA, _t.Monday.AddDays(1));
        var future = await CreateOk(TestDb.Alice, _t.DeskA, _t.Monday.AddDays(3));
        // системата е била спряна; стартира в сряда в 08:00 (преди 10:00)
        _t.Clock.SetSofia(_t.Monday.AddDays(2), 8);
        var (svc, db) = _t.Service();
        await using var _ = db;
        Assert.Equal(2, await svc.AutoCancelExpiredAsync());
        Assert.Equal(BookingStatus.Confirmed, (await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == future.Id)).Status);
        Assert.NotNull(await db.SystemJobs.SingleAsync(j => j.Key == BookingService.AutoCancelJobKey));
    }

    [Fact]
    public async Task No_new_booking_for_today_after_10()
    {
        _t.Clock.SetSofia(_t.Monday, 10, 5);
        var (svc, db) = _t.Service();
        await using var _ = db;
        var r = await svc.CreateAsync(TestDb.Alice, _t.DeskA, _t.Monday, null, null);
        Assert.False(r.Success);
        Assert.Contains("10:00", r.Message);
    }

    [Fact]
    public async Task Ics_has_utc_times_for_sofia_workday()
    {
        var b = await CreateOk(TestDb.Alice, _t.DeskA, _t.Monday);
        var (svc, db) = _t.Service();
        await using var _ = db;
        var full = await svc.GetOwnAsync(TestDb.Alice, b.Id);
        var ics = IcsBuilder.Build(full!, _t.Clock.UtcNow);
        var startUtc = SofiaTime.ToUtc(_t.Monday, new TimeOnly(9, 0));
        Assert.Contains("BEGIN:VCALENDAR", ics);
        Assert.Contains($"DTSTART:{startUtc:yyyyMMdd'T'HHmmss}Z", ics);
        Assert.Contains($"UID:{full!.Code}@", ics);
    }

    [Fact]
    public async Task Csv_contains_bom_header_and_rows()
    {
        await CreateOk(TestDb.Alice, _t.DeskA, _t.Monday);
        var (svc, db) = _t.Service();
        await using var _ = db;
        var rows = await svc.WithDetails(db.Bookings).ToListAsync();
        var bytes = CsvBuilder.Bookings(rows, _t.Monday, _t.Monday);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        var text = System.Text.Encoding.UTF8.GetString(bytes[3..]);
        Assert.Contains("Номер;Дата;", text);
        Assert.Contains("RES-", text);
        Assert.Contains("Алиса", text);
    }
}
