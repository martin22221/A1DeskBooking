using A1DeskBooking.Web.Data;
using A1DeskBooking.Web.Models;

namespace A1DeskBooking.Web.Services;

public class AuditService
{
    private readonly AppDbContext _db;
    private readonly IClock _clock;

    public AuditService(AppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>Добавя запис към текущия контекст (записва се заедно с основното действие).</summary>
    public void Add(AuditCategory category, string action, string details, string? actorId, string actorName,
        AuditLevel level = AuditLevel.Info)
    {
        _db.AuditEntries.Add(new AuditEntry
        {
            TimestampUtc = _clock.UtcNow,
            Category = category,
            Action = action,
            Details = details.Length > 2000 ? details[..2000] : details,
            ActorUserId = actorId,
            ActorName = actorName,
            Level = level
        });
    }

    public async Task LogAsync(AuditCategory category, string action, string details, string? actorId, string actorName,
        AuditLevel level = AuditLevel.Info)
    {
        Add(category, action, details, actorId, actorName, level);
        await _db.SaveChangesAsync();
    }
}
