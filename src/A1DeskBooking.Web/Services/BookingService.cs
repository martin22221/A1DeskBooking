using A1DeskBooking.Web.Data;
using A1DeskBooking.Web.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace A1DeskBooking.Web.Services;

public record OperationResult(bool Success, string Message, Booking? Booking = null)
{
    public static OperationResult Ok(string message, Booking? booking = null) => new(true, message, booking);
    public static OperationResult Fail(string message) => new(false, message);
}

public record OccupancyInfo(int TotalDesks, int Occupied, int Unavailable)
{
    public int Free => Math.Max(0, TotalDesks - Occupied - Unavailable);
    public int Bookable => TotalDesks - Unavailable;
    public int Percent => Bookable == 0 ? 0 : (int)Math.Round(100.0 * Occupied / Bookable);
}

public class BookingService
{
    public const string AutoCancelJobKey = "auto-cancel-no-checkin";

    private readonly AppDbContext _db;
    private readonly SofiaTime _time;
    private readonly AuditService _audit;

    public BookingService(AppDbContext db, SofiaTime time, AuditService audit)
    {
        _db = db;
        _time = time;
        _audit = audit;
    }

    public IQueryable<Booking> WithDetails(IQueryable<Booking> q) =>
        q.Include(b => b.Desk).ThenInclude(d => d.Zone).ThenInclude(z => z.Floor).ThenInclude(f => f.Office)
         .Include(b => b.User);

    public Task<Booking?> GetOwnAsync(string userId, int bookingId) =>
        WithDetails(_db.Bookings).FirstOrDefaultAsync(b => b.Id == bookingId && b.UserId == userId);

    public Task<HashSet<int>> OccupiedDeskIdsAsync(DateOnly date, int? excludeBookingId = null) =>
        _db.Bookings
            .Where(b => b.Date == date && b.Status != BookingStatus.Cancelled && b.Id != (excludeBookingId ?? 0))
            .Select(b => b.DeskId)
            .ToHashSetAsync();

    public async Task<OccupancyInfo> OccupancyAsync(DateOnly date, int? floorId = null, int? officeId = null)
    {
        var desks = _db.Desks.AsQueryable();
        if (floorId is not null) desks = desks.Where(d => d.Zone.FloorId == floorId);
        if (officeId is not null) desks = desks.Where(d => d.Zone.Floor.OfficeId == officeId);
        var total = await desks.CountAsync();
        var unavailable = await desks.CountAsync(d => !d.IsAvailable);
        var occupied = await _db.Bookings.CountAsync(b => b.Date == date && b.Status != BookingStatus.Cancelled
            && desks.Any(d => d.Id == b.DeskId));
        return new OccupancyInfo(total, occupied, unavailable);
    }

    private async Task<Desk?> LoadDeskAsync(int deskId) =>
        await _db.Desks.Include(d => d.Zone).ThenInclude(z => z.Floor).ThenInclude(f => f.Office)
            .FirstOrDefaultAsync(d => d.Id == deskId);

    /// <summary>Създава резервация. Наличността се проверява наново тук, а базата гарантира уникалност.</summary>
    public async Task<OperationResult> CreateAsync(string userId, int deskId, DateOnly date, string? note, string? requestToken)
    {
        if (!string.IsNullOrWhiteSpace(requestToken))
        {
            var existing = await _db.Bookings.AsNoTracking()
                .FirstOrDefaultAsync(b => b.RequestToken == requestToken);
            if (existing is not null)
            {
                return existing.UserId == userId
                    ? OperationResult.Ok("Резервацията вече е създадена.", existing)
                    : OperationResult.Fail("Невалидна заявка.");
            }
        }

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user is null || user.Status != UserStatus.Active)
            return OperationResult.Fail("Профилът ви не е активен.");

        var desk = await LoadDeskAsync(deskId);
        if (desk is null) return OperationResult.Fail("Избраното бюро не съществува.");
        if (!desk.IsAvailable)
            return OperationResult.Fail($"Бюро {desk.Number} е недостъпно: {desk.UnavailableReason ?? "временно извън употреба"}.");

        var office = desk.Zone.Floor.Office;
        var dateError = BookingRules.ValidateDate(date, office, _time.Now);
        if (dateError is not null) return OperationResult.Fail(dateError);

        if (await _db.Bookings.AnyAsync(b => b.UserId == userId && b.Date == date && b.Status != BookingStatus.Cancelled))
            return OperationResult.Fail($"Вече имате активна резервация за {date:dd.MM.yyyy}. Разрешена е една резервация на ден.");
        if (await _db.Bookings.AnyAsync(b => b.DeskId == deskId && b.Date == date && b.Status != BookingStatus.Cancelled))
            return OperationResult.Fail($"Бюро {desk.Number} току-що беше заето за {date:dd.MM.yyyy}. Моля, изберете друго бюро.");

        var booking = new Booking
        {
            UserId = userId,
            DeskId = deskId,
            Date = date,
            StartTime = office.WorkdayStart,
            EndTime = office.WorkdayEnd,
            Status = BookingStatus.Confirmed,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            RequestToken = string.IsNullOrWhiteSpace(requestToken) ? null : requestToken,
            CreatedAtUtc = _time.UtcNow
        };
        _db.Bookings.Add(booking);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            _db.ChangeTracker.Clear();
            return OperationResult.Fail(UniqueViolationMessage(ex, desk.Number, date));
        }

        await _audit.LogAsync(AuditCategory.Booking, "Нова резервация",
            $"{booking.Code}: бюро {desk.Number} ({office.ShortName}, ет. {desk.Zone.Floor.Number}, зона {desk.Zone.Code}) за {date:dd.MM.yyyy}",
            userId, user.FullName);

        booking.Desk = desk;
        booking.User = user;
        return OperationResult.Ok("Резервацията е създадена успешно.", booking);
    }

    /// <summary>
    /// Промяна на дата и/или бюро. Изпълнява се като една транзакция – ако новото място е заето,
    /// старата резервация остава непроменена.
    /// </summary>
    public async Task<OperationResult> ChangeAsync(string userId, int bookingId, int newDeskId, DateOnly newDate, string? note)
    {
        var booking = await _db.Bookings.Include(b => b.User).FirstOrDefaultAsync(b => b.Id == bookingId && b.UserId == userId);
        if (booking is null) return OperationResult.Fail("Резервацията не е намерена.");

        var modifyError = BookingRules.CanModify(booking, _time.Now);
        if (modifyError is not null) return OperationResult.Fail(modifyError);

        var desk = await LoadDeskAsync(newDeskId);
        if (desk is null) return OperationResult.Fail("Избраното бюро не съществува.");
        if (!desk.IsAvailable) return OperationResult.Fail($"Бюро {desk.Number} е недостъпно.");

        var office = desk.Zone.Floor.Office;
        var dateError = BookingRules.ValidateDate(newDate, office, _time.Now);
        if (dateError is not null) return OperationResult.Fail(dateError);

        if (await _db.Bookings.AnyAsync(b => b.Id != bookingId && b.UserId == userId && b.Date == newDate && b.Status != BookingStatus.Cancelled))
            return OperationResult.Fail($"Вече имате друга активна резервация за {newDate:dd.MM.yyyy}. Старата резервация е запазена.");
        if (await _db.Bookings.AnyAsync(b => b.Id != bookingId && b.DeskId == newDeskId && b.Date == newDate && b.Status != BookingStatus.Cancelled))
            return OperationResult.Fail($"Бюро {desk.Number} вече е заето за {newDate:dd.MM.yyyy}. Старата резервация е запазена без промяна.");

        var oldDeskNumber = await _db.Desks.Where(d => d.Id == booking.DeskId).Select(d => d.Number).FirstAsync();
        var old = $"бюро {oldDeskNumber} / {booking.Date:dd.MM.yyyy}";
        booking.DeskId = newDeskId;
        booking.Date = newDate;
        booking.StartTime = office.WorkdayStart;
        booking.EndTime = office.WorkdayEnd;
        booking.Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        booking.UpdatedAtUtc = _time.UtcNow;
        _audit.Add(AuditCategory.Booking, "Промяна на резервация",
            $"{booking.Code}: от {old} към бюро {desk.Number} / {newDate:dd.MM.yyyy}", userId, booking.User.FullName);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            _db.ChangeTracker.Clear();
            return OperationResult.Fail(UniqueViolationMessage(ex, desk.Number, newDate) + " Старата резервация е запазена без промяна.");
        }

        booking.Desk = desk;
        return OperationResult.Ok("Резервацията е променена успешно.", booking);
    }

    public async Task<OperationResult> CancelAsync(string userId, int bookingId)
    {
        var booking = await _db.Bookings.Include(b => b.User).Include(b => b.Desk)
            .FirstOrDefaultAsync(b => b.Id == bookingId && b.UserId == userId);
        if (booking is null) return OperationResult.Fail("Резервацията не е намерена.");

        var error = BookingRules.CanModify(booking, _time.Now);
        if (error is not null) return OperationResult.Fail(error);

        booking.Status = BookingStatus.Cancelled;
        booking.CancelReason = CancelReason.ByUser;
        booking.CancelledAtUtc = _time.UtcNow;
        _audit.Add(AuditCategory.Booking, "Анулиране",
            $"{booking.Code}: бюро {booking.Desk.Number} за {booking.Date:dd.MM.yyyy}", userId, booking.User.FullName);
        await _db.SaveChangesAsync();
        return OperationResult.Ok($"Резервация {booking.Code} е анулирана.", booking);
    }

    /// <summary>Чекиране. Атомарно и идемпотентно – повторното чекиране не променя нищо.</summary>
    public async Task<OperationResult> CheckInAsync(string userId, int bookingId)
    {
        var booking = await _db.Bookings.AsNoTracking().Include(b => b.User).Include(b => b.Desk)
            .FirstOrDefaultAsync(b => b.Id == bookingId && b.UserId == userId);
        if (booking is null) return OperationResult.Fail("Резервацията не е намерена.");
        if (booking.Status == BookingStatus.CheckedIn)
            return OperationResult.Ok("Вече сте чекирани за днес.", booking);

        var error = BookingRules.CanCheckIn(booking, _time.Now);
        if (error is not null) return OperationResult.Fail(error);

        var nowUtc = _time.UtcNow;
        var today = _time.Today;
        // Условно обновяване: само ако все още е "Потвърдена" – пази от състезание с автоматичното анулиране.
        var updated = await _db.Bookings
            .Where(b => b.Id == bookingId && b.UserId == userId && b.Status == BookingStatus.Confirmed && b.Date == today)
            .ExecuteUpdateAsync(s => s
                .SetProperty(b => b.Status, BookingStatus.CheckedIn)
                .SetProperty(b => b.CheckedInAtUtc, nowUtc));

        if (updated == 0)
        {
            var current = await _db.Bookings.AsNoTracking().FirstAsync(b => b.Id == bookingId);
            return current.Status == BookingStatus.CheckedIn
                ? OperationResult.Ok("Вече сте чекирани за днес.", current)
                : OperationResult.Fail("Чекирането не е възможно – резервацията вече е анулирана.");
        }

        await _audit.LogAsync(AuditCategory.Booking, "Чекиране",
            $"{booking.Code}: бюро {booking.Desk.Number}, {SofiaTime.ToLocal(nowUtc):HH:mm} ч.", userId, booking.User.FullName);
        booking.Status = BookingStatus.CheckedIn;
        booking.CheckedInAtUtc = nowUtc;
        return OperationResult.Ok($"Успешно чекиране за бюро {booking.Desk.Number}.", booking);
    }

    /// <summary>
    /// Анулира всички непотвърдени резервации, чийто прозорец за чекиране е изтекъл.
    /// Обработва и пропуснати дни (след спиране на системата). Идемпотентно – засяга само "Потвърдена".
    /// </summary>
    public async Task<int> AutoCancelExpiredAsync()
    {
        var now = _time.Now;
        var today = DateOnly.FromDateTime(now);
        var cutoffInclusive = TimeOnly.FromDateTime(now) >= BookingRules.CheckInCloses ? today : today.AddDays(-1);
        var nowUtc = _time.UtcNow;

        var affected = await _db.Bookings
            .Where(b => b.Status == BookingStatus.Confirmed && b.Date <= cutoffInclusive)
            .Select(b => new { b.Id, b.Date })
            .ToListAsync();

        var count = 0;
        if (affected.Count > 0)
        {
            count = await _db.Bookings
                .Where(b => b.Status == BookingStatus.Confirmed && b.Date <= cutoffInclusive)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(b => b.Status, BookingStatus.Cancelled)
                    .SetProperty(b => b.CancelReason, CancelReason.NoCheckIn)
                    .SetProperty(b => b.CancelledAtUtc, nowUtc));
        }

        var job = await _db.SystemJobs.FirstOrDefaultAsync(j => j.Key == AutoCancelJobKey);
        if (job is null)
        {
            job = new SystemJobState { Key = AutoCancelJobKey };
            _db.SystemJobs.Add(job);
        }
        job.LastRunUtc = nowUtc;
        job.LastResult = count == 0 ? "Няма резервации за анулиране" : $"Анулирани: {count}";

        if (count > 0)
        {
            var dates = string.Join(", ", affected.Select(a => a.Date).Distinct().OrderBy(d => d).Select(d => d.ToString("dd.MM.yyyy")));
            _audit.Add(AuditCategory.System, "Автоматично освобождаване",
                $"Анулирани {count} резервации без чекиране до {BookingRules.CheckInCloses:HH\\:mm} ч. (дати: {dates})",
                null, "Система");
        }
        await _db.SaveChangesAsync();
        return count;
    }

    /// <summary>
    /// Любимо бюро: от профила, а ако не е зададено – най-често резервираното през последните 90 дни.
    /// Броят е за неанулирани резервации на това бюро през текущия месец.
    /// </summary>
    public async Task<ViewModels.FavoriteDeskInfo?> FavoriteDeskAsync(ApplicationUser user)
    {
        var today = _time.Today;
        int? deskId = user.FavoriteDeskId;
        var fromProfile = deskId is not null;
        if (deskId is null)
        {
            var since = today.AddDays(-90);
            deskId = await _db.Bookings
                .Where(b => b.UserId == user.Id && b.Date >= since && b.Status != BookingStatus.Cancelled)
                .GroupBy(b => b.DeskId)
                .OrderByDescending(g => g.Count())
                .Select(g => (int?)g.Key)
                .FirstOrDefaultAsync();
        }
        if (deskId is null) return null;

        var desk = await _db.Desks.Include(d => d.Zone).ThenInclude(z => z.Floor).ThenInclude(f => f.Office)
            .FirstOrDefaultAsync(d => d.Id == deskId);
        if (desk is null) return null;

        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var monthEnd = monthStart.AddMonths(1);
        var times = await _db.Bookings.CountAsync(b => b.UserId == user.Id && b.DeskId == desk.Id
            && b.Date >= monthStart && b.Date < monthEnd && b.Status != BookingStatus.Cancelled);
        return new ViewModels.FavoriteDeskInfo(desk, times, fromProfile);
    }

    public async Task<List<ViewModels.OfficeOption>> OfficeOptionsAsync(bool includeInactive = false)
    {
        var offices = await _db.Offices.Where(o => includeInactive || o.IsActive)
            .Include(o => o.Floors).ThenInclude(f => f.Zones)
            .OrderBy(o => o.Id).AsNoTracking().ToListAsync();
        return offices.Select(o => new ViewModels.OfficeOption(o.Id, o.Name, o.ShortName,
            $"{o.WorkdayStart:HH\\:mm} – {o.WorkdayEnd:HH\\:mm}",
            o.Floors.OrderBy(f => f.Number).Select(f => new ViewModels.FloorOption(f.Id, f.Number, f.Name,
                f.Zones.OrderBy(z => z.Code).Select(z => new ViewModels.ZoneOption(z.Id, z.Code, z.Name)).ToList())).ToList()))
            .ToList();
    }

    internal static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is SqliteException { SqliteErrorCode: 19 };

    private static string UniqueViolationMessage(DbUpdateException ex, string deskNumber, DateOnly date)
    {
        var msg = ex.InnerException?.Message ?? "";
        if (msg.Contains("UserId"))
            return $"Вече имате активна резервация за {date:dd.MM.yyyy}. Разрешена е една резервация на ден.";
        if (msg.Contains("RequestToken"))
            return "Тази заявка вече е обработена.";
        return $"Бюро {deskNumber} току-що беше заето от друг служител за {date:dd.MM.yyyy}. Моля, изберете друго бюро.";
    }
}
