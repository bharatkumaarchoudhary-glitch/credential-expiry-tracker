using CredentialTracker.Core;

namespace CredentialTracker.Api;

/// <summary>
/// Stand-in for email/SMS. Logs the staff ID and credential, never the person's name,
/// so application logs stay free of personal data.
/// </summary>
public sealed class LoggingNotificationSender(ILogger<LoggingNotificationSender> logger) : INotificationSender
{
    public Task SendAsync(Reminder reminder, CancellationToken ct)
    {
        logger.LogInformation("Reminder to {StaffId}: {Credential} ({Threshold}-day notice) {Message}",
            reminder.StaffId, reminder.Type, reminder.Threshold, reminder.Message);
        return Task.CompletedTask;
    }
}

/// <summary>Runs the expiry scan at start-up and then once per configured interval.</summary>
public sealed class DailyExpiryScanService(
    ExpiryScanner scanner,
    TimeProvider clock,
    IConfiguration configuration,
    ILogger<DailyExpiryScanService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromHours(configuration.GetValue("ExpiryScan:IntervalHours", 24.0));
        using var timer = new PeriodicTimer(interval, clock);

        do
        {
            try
            {
                var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
                var result = await scanner.RunOnceAsync(today, stoppingToken);
                logger.LogInformation("Expiry scan for {Date}: {Staff} staff checked, {Sent} reminders sent, {Failures} failed",
                    today, result.StaffChecked, result.RemindersSent, result.SendFailures);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One bad run must not stop tomorrow's run.
                logger.LogError(ex, "Expiry scan failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
