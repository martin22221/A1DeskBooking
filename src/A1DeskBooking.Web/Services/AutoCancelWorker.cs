namespace A1DeskBooking.Web.Services;

/// <summary>
/// Фонов процес, който работи без отворена страница. Изпълнява се при старт (обработва пропуснати
/// изпълнения след спиране) и след това на всяка минута. Логиката е идемпотентна.
/// </summary>
public class AutoCancelWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<AutoCancelWorker> _log;
    private readonly TimeSpan _interval;

    public AutoCancelWorker(IServiceScopeFactory scopes, ILogger<AutoCancelWorker> log, IConfiguration config)
    {
        _scopes = scopes;
        _log = log;
        _interval = TimeSpan.FromSeconds(Math.Max(5, config.GetValue("Jobs:AutoCancelIntervalSeconds", 60)));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var svc = scope.ServiceProvider.GetRequiredService<BookingService>();
                var count = await svc.AutoCancelExpiredAsync();
                if (count > 0) _log.LogInformation("Автоматично анулирани резервации без чекиране: {Count}", count);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _log.LogError(ex, "Грешка при автоматичното анулиране");
            }

            try { await Task.Delay(_interval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}
