using System.Globalization;
using System.Text;
using A1DeskBooking.Web.Models;

namespace A1DeskBooking.Web.Services;

public static class IcsBuilder
{
    public static string Build(Booking b, DateTime nowUtc)
    {
        var desk = b.Desk;
        var zone = desk.Zone;
        var office = zone.Floor.Office;
        var startUtc = SofiaTime.ToUtc(b.Date, b.StartTime);
        var endUtc = SofiaTime.ToUtc(b.Date, b.EndTime);
        static string Fmt(DateTime d) => d.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

        var sb = new StringBuilder();
        sb.Append("BEGIN:VCALENDAR\r\n");
        sb.Append("VERSION:2.0\r\n");
        sb.Append("PRODID:-//A1 Office Desk Booking//BG\r\n");
        sb.Append("CALSCALE:GREGORIAN\r\n");
        sb.Append("METHOD:PUBLISH\r\n");
        sb.Append("BEGIN:VEVENT\r\n");
        sb.Append($"UID:{b.Code}@a1-desk-booking\r\n");
        sb.Append($"DTSTAMP:{Fmt(nowUtc)}\r\n");
        sb.Append($"DTSTART:{Fmt(startUtc)}\r\n");
        sb.Append($"DTEND:{Fmt(endUtc)}\r\n");
        sb.Append(Fold($"SUMMARY:{Escape($"Бюро {desk.Number} – {office.ShortName}")}"));
        sb.Append(Fold($"LOCATION:{Escape($"{office.Name}, {office.Address}, етаж {zone.Floor.Number}, зона {zone.Code}")}"));
        sb.Append(Fold($"DESCRIPTION:{Escape($"Резервация {b.Code}. Чекиране между {BookingRules.CheckInOpens:HH\\:mm} и {BookingRules.CheckInCloses:HH\\:mm} ч., иначе резервацията се анулира автоматично.")}"));
        sb.Append("STATUS:CONFIRMED\r\n");
        sb.Append("BEGIN:VALARM\r\nTRIGGER:-PT30M\r\nACTION:DISPLAY\r\nDESCRIPTION:Напомняне за резервирано бюро\r\nEND:VALARM\r\n");
        sb.Append("END:VEVENT\r\n");
        sb.Append("END:VCALENDAR\r\n");
        return sb.ToString();
    }

    private static string Escape(string s) =>
        s.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\n", "\\n");

    /// <summary>Сгъване на редове до 75 октета по RFC 5545 (без разделяне на UTF-8 символи).</summary>
    private static string Fold(string line)
    {
        var sb = new StringBuilder();
        var bytes = 0;
        foreach (var ch in line)
        {
            var len = Encoding.UTF8.GetByteCount(ch.ToString());
            if (bytes + len > 74)
            {
                sb.Append("\r\n ");
                bytes = 1;
            }
            sb.Append(ch);
            bytes += len;
        }
        sb.Append("\r\n");
        return sb.ToString();
    }
}

public static class CsvBuilder
{
    public static byte[] Bookings(IEnumerable<Booking> bookings, DateOnly from, DateOnly to)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Справка за резервации {from:dd.MM.yyyy} - {to:dd.MM.yyyy}");
        sb.AppendLine("Номер;Дата;Начало;Край;Служител;Имейл;Отдел;Офис;Етаж;Зона;Бюро;Статус;Причина за анулиране;Чекиране;Бележка");
        foreach (var b in bookings)
        {
            var z = b.Desk.Zone;
            sb.AppendLine(string.Join(';', new[]
            {
                b.Code,
                b.Date.ToString("dd.MM.yyyy"),
                b.StartTime.ToString("HH:mm"),
                b.EndTime.ToString("HH:mm"),
                b.User.FullName,
                b.User.Email ?? "",
                b.User.Department,
                z.Floor.Office.Name,
                z.Floor.Number.ToString(),
                $"{z.Code} {z.Name}",
                b.Desk.Number,
                BookingRules.StatusLabel(b.Status),
                BookingRules.CancelReasonLabel(b.CancelReason),
                b.CheckedInAtUtc is null ? "" : SofiaTime.ToLocal(b.CheckedInAtUtc.Value).ToString("HH:mm"),
                b.Note ?? ""
            }.Select(Cell)));
        }
        // UTF-8 с BOM, за да се отваря коректно на кирилица в Excel; ";" е стандартният разделител за bg-BG
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    private static string Cell(string v)
    {
        // Защита от CSV/формула инжекция
        if (v.Length > 0 && "=+-@\t\r".Contains(v[0])) v = "'" + v;
        return v.IndexOfAny(new[] { ';', '"', '\n', '\r' }) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }
}
