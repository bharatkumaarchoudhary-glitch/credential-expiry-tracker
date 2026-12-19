using CredentialTracker.Core;

namespace CredentialTracker.Tests;

public class ValidityRuleTests
{
    [Theory]
    [InlineData("2026-10-15", "2027-03-31")] // autumn shot covers the coming season
    [InlineData("2027-02-10", "2027-03-31")] // late-season shot still ends 31 March
    [InlineData("2027-03-31", "2027-03-31")]
    [InlineData("2027-04-01", "2028-03-31")] // after the season ends, counts for the next one
    public void Flu_vaccine_is_valid_until_the_end_of_its_season(string issued, string expected)
    {
        var rule = new ValidityRule.Seasonal();

        var until = rule.ValidUntil(new Credential("S1", CredentialType.InfluenzaVaccine, DateOnly.Parse(issued)));

        Assert.Equal(DateOnly.Parse(expected), until);
    }

    [Fact]
    public void Annual_test_is_valid_for_twelve_months_less_a_day()
    {
        var rule = new ValidityRule.MonthsAfterIssue(12);

        var until = rule.ValidUntil(new Credential("S1", CredentialType.TbTest, new DateOnly(2026, 3, 1)));

        Assert.Equal(new DateOnly(2027, 2, 28), until);
    }

    [Fact]
    public void Document_rule_requires_an_expiry_date()
    {
        var rule = new ValidityRule.FromDocument();

        Assert.Throws<InvalidOperationException>(() =>
            rule.ValidUntil(new Credential("S1", CredentialType.NursingLicense, new DateOnly(2025, 1, 1))));
    }
}

public class ComplianceEvaluatorTests
{
    private static readonly DateOnly Today = new(2026, 12, 19);
    private static readonly StaffMember Nurse = new("S1", "Test Nurse", StaffRole.RegisteredNurse, "ICU");
    private static readonly ComplianceEvaluator Evaluator = new(RequirementPolicy.Default());

    private static List<Credential> FullyCompliantNurse() =>
    [
        new("S1", CredentialType.NursingLicense, new DateOnly(2025, 6, 1), new DateOnly(2027, 6, 1)),
        new("S1", CredentialType.BlsCertification, new DateOnly(2025, 6, 1), new DateOnly(2027, 6, 1)),
        new("S1", CredentialType.TbTest, new DateOnly(2026, 9, 1)),
        new("S1", CredentialType.HepatitisBSeries, new DateOnly(2015, 1, 1)),
        new("S1", CredentialType.MmrImmunity, new DateOnly(2001, 1, 1)),
        new("S1", CredentialType.InfluenzaVaccine, new DateOnly(2026, 10, 1)),
        new("S1", CredentialType.BackgroundCheck, new DateOnly(2025, 1, 10))
    ];

    [Fact]
    public void Nurse_with_everything_valid_is_compliant()
    {
        var report = Evaluator.Evaluate(Nurse, FullyCompliantNurse(), Today);

        Assert.Equal(OverallStatus.Compliant, report.Overall);
        Assert.Equal(7, report.Requirements.Count);
    }

    [Fact]
    public void Expiry_inside_the_warning_window_makes_the_person_at_risk()
    {
        var credentials = FullyCompliantNurse();
        credentials[1] = credentials[1] with { ExpiresOn = Today.AddDays(10) };

        var report = Evaluator.Evaluate(Nurse, credentials, Today);

        Assert.Equal(OverallStatus.AtRisk, report.Overall);
        var bls = Assert.Single(report.Requirements, r => r.Type == CredentialType.BlsCertification);
        Assert.Equal(RequirementStatus.ExpiringSoon, bls.Status);
        Assert.Equal(10, bls.DaysRemaining);
    }

    [Fact]
    public void Anything_expired_or_missing_makes_the_person_non_compliant()
    {
        var expired = FullyCompliantNurse();
        expired[2] = new Credential("S1", CredentialType.TbTest, new DateOnly(2025, 11, 1));

        var missing = FullyCompliantNurse().Where(c => c.Type != CredentialType.MmrImmunity).ToList();

        Assert.Equal(OverallStatus.NonCompliant, Evaluator.Evaluate(Nurse, expired, Today).Overall);
        Assert.Equal(RequirementStatus.Missing,
            Assert.Single(Evaluator.Evaluate(Nurse, missing, Today).Requirements, r => r.Type == CredentialType.MmrImmunity).Status);
    }

    [Fact]
    public void The_newest_renewal_counts()
    {
        var credentials = FullyCompliantNurse();
        credentials.Add(new Credential("S1", CredentialType.TbTest, new DateOnly(2025, 6, 1))); // older, expired

        var report = Evaluator.Evaluate(Nurse, credentials, Today);

        var tb = Assert.Single(report.Requirements, r => r.Type == CredentialType.TbTest);
        Assert.Equal(RequirementStatus.Compliant, tb.Status);
        Assert.Equal(new DateOnly(2027, 8, 31), tb.ValidUntil);
    }

    [Fact]
    public void Documents_dated_after_the_report_date_are_ignored()
    {
        var credentials = FullyCompliantNurse()
            .Where(c => c.Type != CredentialType.TbTest)
            .Append(new Credential("S1", CredentialType.TbTest, Today.AddDays(5)))
            .ToList();

        var report = Evaluator.Evaluate(Nurse, credentials, Today);

        Assert.Equal(RequirementStatus.Missing,
            Assert.Single(report.Requirements, r => r.Type == CredentialType.TbTest).Status);
    }

    [Fact]
    public void Requirements_depend_on_role()
    {
        var policy = RequirementPolicy.Default();

        Assert.Contains(policy.For(StaffRole.Physician), r => r.Type == CredentialType.AclsCertification);
        Assert.DoesNotContain(policy.For(StaffRole.LabTechnician), r => r.Type == CredentialType.AclsCertification);
    }
}

public class ReminderPlannerTests
{
    private static readonly StaffMember Nurse = new("S1", "Test Nurse", StaffRole.RegisteredNurse, "ICU");

    private static ComplianceReport ReportWithDaysLeft(int days)
    {
        var today = new DateOnly(2026, 12, 19);
        var until = today.AddDays(days);
        var status = days < 0 ? RequirementStatus.Expired : RequirementStatus.ExpiringSoon;
        return new ComplianceReport(Nurse, today, OverallStatus.AtRisk,
            [new RequirementResult(CredentialType.BlsCertification, status, until, days, "test")]);
    }

    [Theory]
    [InlineData(90, null)]
    [InlineData(60, 60)]
    [InlineData(45, 60)]
    [InlineData(30, 30)]
    [InlineData(5, 7)]
    [InlineData(0, 0)]
    [InlineData(-4, 0)]
    public void Picks_the_most_urgent_threshold_reached(int daysLeft, int? expectedThreshold)
    {
        var reminders = new ReminderPlanner().DueReminders(ReportWithDaysLeft(daysLeft), _ => false).ToList();

        if (expectedThreshold is null)
        {
            Assert.Empty(reminders);
        }
        else
        {
            Assert.Equal(expectedThreshold, Assert.Single(reminders).Threshold);
        }
    }

    [Fact]
    public void A_reminder_already_sent_is_not_sent_again()
    {
        var planner = new ReminderPlanner();
        var first = Assert.Single(planner.DueReminders(ReportWithDaysLeft(20), _ => false));

        var second = planner.DueReminders(ReportWithDaysLeft(20), key => key == first.Key);

        Assert.Empty(second);
    }

    [Fact]
    public void Expired_credentials_get_a_do_not_schedule_message()
    {
        var reminder = Assert.Single(new ReminderPlanner().DueReminders(ReportWithDaysLeft(-3), _ => false));

        Assert.Contains("Do not schedule", reminder.Message);
    }
}
