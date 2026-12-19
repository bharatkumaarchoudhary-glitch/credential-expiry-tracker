using System.Collections.Concurrent;

namespace CredentialTracker.Core;

public interface ICredentialStore
{
    IReadOnlyList<StaffMember> Staff();

    StaffMember? FindStaff(string staffId);

    IReadOnlyList<Credential> CredentialsFor(string staffId);

    void AddCredential(Credential credential);

    bool WasReminderSent(string key);

    void MarkReminderSent(string key);
}

public interface INotificationSender
{
    Task SendAsync(Reminder reminder, CancellationToken ct);
}

public sealed record ScanResult(int StaffChecked, int RemindersSent, int SendFailures);

/// <summary>
/// One pass of the daily job: evaluate everyone, send the reminders that are due, and
/// remember each one only after it was sent, so a failed send is retried on the next run.
/// </summary>
public sealed class ExpiryScanner(
    ICredentialStore store,
    ComplianceEvaluator evaluator,
    ReminderPlanner planner,
    INotificationSender sender)
{
    public async Task<ScanResult> RunOnceAsync(DateOnly asOf, CancellationToken ct)
    {
        var sent = 0;
        var failures = 0;
        var staff = store.Staff();

        foreach (var member in staff)
        {
            ct.ThrowIfCancellationRequested();
            var report = evaluator.Evaluate(member, store.CredentialsFor(member.Id), asOf);

            foreach (var reminder in planner.DueReminders(report, store.WasReminderSent))
            {
                try
                {
                    await sender.SendAsync(reminder, ct);
                    store.MarkReminderSent(reminder.Key);
                    sent++;
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    failures++;
                }
            }
        }

        return new ScanResult(staff.Count, sent, failures);
    }
}

/// <summary>Thread-safe in-memory store for development and tests.</summary>
public sealed class InMemoryCredentialStore : ICredentialStore
{
    private readonly Dictionary<string, StaffMember> _staff;
    private readonly ConcurrentDictionary<string, ConcurrentQueue<Credential>> _credentials = new();
    private readonly ConcurrentDictionary<string, byte> _sentReminders = new();

    public InMemoryCredentialStore(IEnumerable<StaffMember> staff, IEnumerable<Credential> credentials)
    {
        _staff = staff.ToDictionary(s => s.Id);
        foreach (var credential in credentials)
        {
            AddCredential(credential);
        }
    }

    public IReadOnlyList<StaffMember> Staff() => _staff.Values.OrderBy(s => s.Id, StringComparer.Ordinal).ToList();

    public StaffMember? FindStaff(string staffId) => _staff.GetValueOrDefault(staffId);

    public IReadOnlyList<Credential> CredentialsFor(string staffId) =>
        _credentials.TryGetValue(staffId, out var queue) ? queue.ToList() : [];

    public void AddCredential(Credential credential)
    {
        if (!_staff.ContainsKey(credential.StaffId))
        {
            throw new KeyNotFoundException($"Unknown staff member {credential.StaffId}.");
        }

        _credentials.GetOrAdd(credential.StaffId, _ => new ConcurrentQueue<Credential>()).Enqueue(credential);
    }

    public bool WasReminderSent(string key) => _sentReminders.ContainsKey(key);

    public void MarkReminderSent(string key) => _sentReminders.TryAdd(key, 0);
}
