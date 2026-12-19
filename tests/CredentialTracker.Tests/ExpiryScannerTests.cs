using CredentialTracker.Api;
using CredentialTracker.Core;

namespace CredentialTracker.Tests;

public class ExpiryScannerTests
{
    private static readonly DateOnly Today = new(2026, 12, 19);

    private sealed class RecordingSender(int failFirst = 0) : INotificationSender
    {
        private int _failuresLeft = failFirst;

        public List<Reminder> Sent { get; } = new();

        public Task SendAsync(Reminder reminder, CancellationToken ct)
        {
            if (_failuresLeft > 0)
            {
                _failuresLeft--;
                throw new HttpRequestException("mail server down");
            }

            Sent.Add(reminder);
            return Task.CompletedTask;
        }
    }

    private static (ExpiryScanner Scanner, RecordingSender Sender) Create(int failFirst = 0)
    {
        var staff = new[] { new StaffMember("S1", "Test Tech", StaffRole.LabTechnician, "Laboratory") };
        var credentials = new[]
        {
            new Credential("S1", CredentialType.TbTest, Today.AddDays(-360)),         // 4 days left
            new Credential("S1", CredentialType.HepatitisBSeries, new DateOnly(2010, 1, 1)),
            new Credential("S1", CredentialType.InfluenzaVaccine, new DateOnly(2026, 10, 1)),
            new Credential("S1", CredentialType.BackgroundCheck, new DateOnly(2025, 1, 1))
        };

        var store = new InMemoryCredentialStore(staff, credentials);
        var sender = new RecordingSender(failFirst);
        var scanner = new ExpiryScanner(store, new ComplianceEvaluator(RequirementPolicy.Default()), new ReminderPlanner(), sender);
        return (scanner, sender);
    }

    [Fact]
    public async Task Running_twice_on_the_same_day_sends_each_reminder_once()
    {
        var (scanner, sender) = Create();

        var first = await scanner.RunOnceAsync(Today, CancellationToken.None);
        var second = await scanner.RunOnceAsync(Today, CancellationToken.None);

        Assert.Equal(1, first.RemindersSent);
        Assert.Equal(0, second.RemindersSent);
        Assert.Equal(CredentialType.TbTest, Assert.Single(sender.Sent).Type);
    }

    [Fact]
    public async Task A_failed_send_is_retried_on_the_next_run()
    {
        var (scanner, sender) = Create(failFirst: 1);

        var first = await scanner.RunOnceAsync(Today, CancellationToken.None);
        var second = await scanner.RunOnceAsync(Today, CancellationToken.None);

        Assert.Equal(1, first.SendFailures);
        Assert.Equal(1, second.RemindersSent);
        Assert.Single(sender.Sent);
    }

    [Fact]
    public async Task Crossing_a_new_threshold_sends_a_new_reminder()
    {
        var (scanner, sender) = Create();

        await scanner.RunOnceAsync(Today.AddDays(-30), CancellationToken.None); // 34 days left -> 60-day notice
        await scanner.RunOnceAsync(Today, CancellationToken.None);              // 4 days left  -> 7-day notice

        Assert.Equal([60, 7], sender.Sent.Select(r => r.Threshold));
    }
}

public class SeedDataTests
{
    [Fact]
    public void Generated_data_is_mostly_compliant_with_some_problems()
    {
        var today = new DateOnly(2026, 12, 19);
        var (staff, credentials) = SeedData.Generate(today);
        var evaluator = new ComplianceEvaluator(RequirementPolicy.Default());

        var overall = staff.Select(s => evaluator.Evaluate(s, credentials, today).Overall).ToList();

        Assert.Equal(200, staff.Count);
        Assert.True(overall.Count(o => o == OverallStatus.Compliant) > overall.Count / 2);
        Assert.Contains(OverallStatus.AtRisk, overall);
        Assert.Contains(OverallStatus.NonCompliant, overall);
        Assert.DoesNotContain(credentials, c => c.IssuedOn > today);
    }
}
