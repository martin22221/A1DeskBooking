using A1DeskBooking.Web.Models;
using A1DeskBooking.Web.Services;

namespace A1DeskBooking.Tests;

public class BookingRulesTests
{
    private static readonly Office Office = new() { Name = "Офис", WorkdayStart = new(9, 0), WorkdayEnd = new(18, 0) };
    private static readonly DateOnly Mon = new(2026, 12, 7);

    private static DateTime At(DateOnly d, int h, int m = 0) => d.ToDateTime(new TimeOnly(h, m));

    [Fact]
    public void Past_date_is_rejected() =>
        Assert.NotNull(BookingRules.ValidateDate(Mon.AddDays(-1), Office, At(Mon, 8)));

    [Fact]
    public void Up_to_30_days_ahead_is_allowed_31_is_not()
    {
        var thursday = new DateOnly(2026, 12, 3); // +30 = 02.01.2027 (събота) → използваме офис, отворен и в уикенда
        var open = new Office { Name = "X", OpenOnWeekends = true };
        Assert.Null(BookingRules.ValidateDate(thursday.AddDays(30), open, At(thursday, 8)));
        Assert.NotNull(BookingRules.ValidateDate(thursday.AddDays(31), open, At(thursday, 8)));
    }

    [Fact]
    public void Today_is_allowed_before_10_and_rejected_from_10()
    {
        Assert.Null(BookingRules.ValidateDate(Mon, Office, At(Mon, 9, 59)));
        Assert.NotNull(BookingRules.ValidateDate(Mon, Office, At(Mon, 10, 0)));
    }

    [Fact]
    public void Weekend_is_rejected_when_office_is_closed() =>
        Assert.NotNull(BookingRules.ValidateDate(new DateOnly(2026, 12, 5), Office, At(Mon.AddDays(-3), 8)));

    [Theory]
    [InlineData(6, 59, false)]
    [InlineData(7, 0, true)]
    [InlineData(9, 59, true)]
    [InlineData(10, 0, false)]
    [InlineData(10, 1, false)]
    public void Check_in_window_is_07_00_inclusive_to_10_00_exclusive(int h, int m, bool allowed)
    {
        var b = new Booking { Date = Mon, StartTime = new(9, 0), Status = BookingStatus.Confirmed };
        Assert.Equal(allowed, BookingRules.CanCheckIn(b, At(Mon, h, m)) is null);
    }

    [Fact]
    public void Check_in_only_on_the_booking_day() =>
        Assert.NotNull(BookingRules.CanCheckIn(new Booking { Date = Mon.AddDays(1), Status = BookingStatus.Confirmed }, At(Mon, 8)));

    [Fact]
    public void Change_allowed_until_two_hours_before_start()
    {
        var b = new Booking { Date = Mon, StartTime = new(9, 0), Status = BookingStatus.Confirmed };
        Assert.Null(BookingRules.CanModify(b, At(Mon, 7, 0)));
        Assert.NotNull(BookingRules.CanModify(b, At(Mon, 7, 1)));
    }

    [Fact]
    public void Checked_in_and_cancelled_cannot_be_modified()
    {
        Assert.NotNull(BookingRules.CanModify(new Booking { Date = Mon.AddDays(5), StartTime = new(9, 0), Status = BookingStatus.CheckedIn }, At(Mon, 8)));
        Assert.NotNull(BookingRules.CanModify(new Booking { Date = Mon.AddDays(5), StartTime = new(9, 0), Status = BookingStatus.Cancelled }, At(Mon, 8)));
    }

    [Fact]
    public void Time_category_is_independent_from_status()
    {
        var past = new Booking { Date = Mon.AddDays(-1), Status = BookingStatus.Cancelled };
        var future = new Booking { Date = Mon.AddDays(1), Status = BookingStatus.Confirmed };
        Assert.Equal("Минала", BookingRules.TimeCategoryLabel(past, Mon));
        Assert.Equal("Предстояща", BookingRules.TimeCategoryLabel(future, Mon));
        Assert.Equal("Днес", BookingRules.TimeCategoryLabel(new Booking { Date = Mon }, Mon));
    }
}
