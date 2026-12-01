using A1DeskBooking.Web.Models;

namespace A1DeskBooking.Web.Services;

/// <summary>
/// Единствен източник на бизнес правилата. Използва се от всички екрани и от сървърната логика.
/// </summary>
public static class BookingRules
{
    public const int MaxDaysAhead = 30;
    public static readonly TimeSpan ChangeDeadline = TimeSpan.FromHours(2);
    public static readonly TimeOnly CheckInOpens = new(7, 0);
    /// <summary>Краен час за чекиране (не се включва). В този час непотвърдените резервации се анулират.</summary>
    public static readonly TimeOnly CheckInCloses = new(10, 0);

    public static DateOnly LastBookableDate(DateOnly today) => today.AddDays(MaxDaysAhead);

    /// <summary>Първата дата, за която все още може да се прави нова резервация.</summary>
    public static DateOnly FirstBookableDate(DateTime sofiaNow)
    {
        var today = DateOnly.FromDateTime(sofiaNow);
        return TimeOnly.FromDateTime(sofiaNow) >= CheckInCloses ? today.AddDays(1) : today;
    }

    /// <summary>Проверка дали датата е допустима за нова (или променена) резервация. Връща null при успех.</summary>
    public static string? ValidateDate(DateOnly date, Office office, DateTime sofiaNow)
    {
        var today = DateOnly.FromDateTime(sofiaNow);
        if (date < today)
            return "Не можете да резервирате място за минала дата.";
        if (date > LastBookableDate(today))
            return $"Резервации се приемат до {MaxDaysAhead} календарни дни напред (най-късно {LastBookableDate(today):dd.MM.yyyy}).";
        if (date == today && TimeOnly.FromDateTime(sofiaNow) >= CheckInCloses)
            return $"След {CheckInCloses:HH\\:mm} ч. не се приемат резервации за текущия ден, защото прозорецът за чекиране е изтекъл.";
        if (!office.OpenOnWeekends && date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            return $"Офис „{office.Name}“ не работи в събота и неделя.";
        if (!office.IsActive)
            return $"Офис „{office.Name}“ временно не приема резервации.";
        return null;
    }

    public static DateTime StartLocal(Booking b) => b.Date.ToDateTime(b.StartTime);

    /// <summary>Може ли служителят сам да промени или анулира резервацията. Връща null при успех.</summary>
    public static string? CanModify(Booking b, DateTime sofiaNow)
    {
        if (b.Status == BookingStatus.Cancelled)
            return "Резервацията вече е анулирана.";
        if (b.Status == BookingStatus.CheckedIn)
            return "Резервацията е с потвърдено присъствие и не може да се променя.";
        if (StartLocal(b) - sofiaNow < ChangeDeadline)
            return $"Промяна и анулиране са възможни най-късно {ChangeDeadline.TotalHours:0} часа преди началото ({StartLocal(b).Add(-ChangeDeadline):dd.MM.yyyy HH:mm} ч.).";
        return null;
    }

    /// <summary>Може ли служителят да се чекира за резервацията сега. Връща null при успех.</summary>
    public static string? CanCheckIn(Booking b, DateTime sofiaNow)
    {
        var today = DateOnly.FromDateTime(sofiaNow);
        var time = TimeOnly.FromDateTime(sofiaNow);
        if (b.Status == BookingStatus.CheckedIn)
            return "Вече сте чекирани за тази резервация.";
        if (b.Status == BookingStatus.Cancelled)
            return "Резервацията е анулирана.";
        if (b.Date != today)
            return "Чекиране е възможно само в деня на резервацията.";
        if (time < CheckInOpens)
            return $"Чекирането започва в {CheckInOpens:HH\\:mm} ч.";
        if (time >= CheckInCloses)
            return $"Срокът за чекиране изтече в {CheckInCloses:HH\\:mm} ч.";
        return null;
    }

    public static bool IsUpcoming(Booking b, DateOnly today) => b.Date >= today;

    public static string TimeCategoryLabel(Booking b, DateOnly today) =>
        b.Date > today ? "Предстояща" : b.Date == today ? "Днес" : "Минала";

    public static string StatusLabel(BookingStatus s) => s switch
    {
        BookingStatus.Confirmed => "Потвърдена",
        BookingStatus.CheckedIn => "Чекиран",
        BookingStatus.Cancelled => "Анулирана",
        _ => s.ToString()
    };

    public static string CancelReasonLabel(CancelReason r) => r switch
    {
        CancelReason.ByUser => "Анулирана от служителя",
        CancelReason.NoCheckIn => $"Автоматично – липсва чекиране до {CheckInCloses:HH\\:mm} ч.",
        CancelReason.ByAdmin => "Анулирана от администратор",
        CancelReason.DeskUnavailable => "Бюрото е обявено за недостъпно",
        CancelReason.UserBlocked => "Профилът е блокиран",
        _ => ""
    };
}
