namespace CredentialTracker.Core;

public sealed record Reminder(string Key, string StaffId, CredentialType Type, DateOnly ValidUntil, int Threshold, string Message);

/// <summary>
/// Decides which expiry reminders are due. Each reminder has a stable key
/// (staff, credential, expiry date, threshold), so a daily job that runs twice, or is
/// restarted half-way, never sends the same reminder twice. A renewal changes the
/// expiry date, which starts a fresh set of reminders.
/// </summary>
public sealed class ReminderPlanner(IReadOnlyList<int>? thresholdsInDays = null)
{
    private readonly int[] _thresholds = (thresholdsInDays ?? [60, 30, 7, 0]).OrderByDescending(d => d).ToArray();

    public IReadOnlyList<int> Thresholds => _thresholds;

    public IEnumerable<Reminder> DueReminders(ComplianceReport report, Func<string, bool> wasAlreadySent)
    {
        foreach (var requirement in report.Requirements)
        {
            if (requirement is not { ValidUntil: { } until, DaysRemaining: { } days })
            {
                continue;
            }

            // Only the most urgent threshold reached is sent, so someone who is first
            // checked 5 days before expiry gets one reminder, not three.
            var threshold = _thresholds.Where(t => days <= t).DefaultIfEmpty(int.MinValue).Min();
            if (threshold == int.MinValue)
            {
                continue;
            }

            var key = $"{report.Staff.Id}|{requirement.Type}|{until:yyyy-MM-dd}|{threshold}";
            if (wasAlreadySent(key))
            {
                continue;
            }

            var message = days < 0
                ? $"{requirement.Type} expired on {until:yyyy-MM-dd}. Do not schedule for patient care until renewed."
                : days == 0
                    ? $"{requirement.Type} expires today ({until:yyyy-MM-dd})."
                    : $"{requirement.Type} expires in {days} days ({until:yyyy-MM-dd}).";

            yield return new Reminder(key, report.Staff.Id, requirement.Type, until, threshold, message);
        }
    }
}
