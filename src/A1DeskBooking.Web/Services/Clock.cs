namespace A1DeskBooking.Web.Services;

public interface IClock
{
    DateTime UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;
}

/// <summary>
/// Часовник с фиксирано изместване – само за ръчна проверка в среда Development
/// (настройка "Clock:SofiaNowOverride", напр. "2026-12-01T08:30").
/// </summary>
public sealed class OffsetClock : IClock
{
    private readonly TimeSpan _offset;
    public OffsetClock(DateTime targetUtc) => _offset = targetUtc - DateTime.UtcNow;
    public DateTime UtcNow => DateTime.UtcNow + _offset;
}

/// <summary>Всички дати и часове в системата се определят по Europe/Sofia.</summary>
public sealed class SofiaTime
{
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Sofia");
    private readonly IClock _clock;

    public SofiaTime(IClock clock) => _clock = clock;

    public DateTime UtcNow => _clock.UtcNow;
    public DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(_clock.UtcNow, DateTimeKind.Utc), Zone);
    public DateOnly Today => DateOnly.FromDateTime(Now);
    public TimeOnly TimeOfDay => TimeOnly.FromDateTime(Now);

    public static DateTime ToUtc(DateOnly date, TimeOnly time)
    {
        var local = DateTime.SpecifyKind(date.ToDateTime(time), DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(local, Zone);
    }

    public static DateTime ToLocal(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);
}
