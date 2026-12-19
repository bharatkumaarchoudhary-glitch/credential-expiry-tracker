using CredentialTracker.Core;

namespace CredentialTracker.Api;

/// <summary>
/// Synthetic staff and credentials relative to "today", so the dashboard always shows a
/// realistic mix: mostly compliant, some expiring soon, a few expired or missing.
/// No real people.
/// </summary>
public static class SeedData
{
    private static readonly string[] Departments = ["Emergency", "ICU", "Surgery", "Pediatrics", "Laboratory"];
    private static readonly string[] FirstNames = ["Avery", "Jordan", "Riley", "Casey", "Morgan", "Taylor", "Quinn", "Reese", "Skyler", "Rowan"];
    private static readonly string[] LastNames = ["Hart", "Nguyen", "Patel", "Okafor", "Garcia", "Kowalski", "Haddad", "Lindqvist", "Mensah", "Romero"];

    public static (List<StaffMember> Staff, List<Credential> Credentials) Generate(DateOnly today, int count = 200, int seed = 11)
    {
        var random = new Random(seed);
        var policy = RequirementPolicy.Default();
        var staff = new List<StaffMember>();
        var credentials = new List<Credential>();

        for (var i = 1; i <= count; i++)
        {
            var department = Departments[random.Next(Departments.Length)];
            var role = department == "Laboratory"
                ? StaffRole.LabTechnician
                : random.NextDouble() switch
                {
                    < 0.60 => StaffRole.RegisteredNurse,
                    < 0.85 => StaffRole.Physician,
                    _ => StaffRole.ClinicalStudent
                };

            var member = new StaffMember(
                $"S{i:D4}",
                $"{FirstNames[random.Next(FirstNames.Length)]} {LastNames[random.Next(LastNames.Length)]}",
                role,
                department);
            staff.Add(member);

            foreach (var (type, rule) in policy.For(role))
            {
                var roll = random.NextDouble();
                if (roll < 0.004)
                {
                    continue; // missing
                }

                // How many days of validity are left: mostly plenty, sometimes close or past.
                var daysLeft = roll switch
                {
                    < 0.015 => -random.Next(1, 60),  // expired
                    < 0.065 => random.Next(0, 31),   // expiring within 30 days
                    < 0.14 => random.Next(31, 61),   // 31 to 60 days
                    _ => random.Next(61, 700)
                };

                credentials.Add(rule switch
                {
                    ValidityRule.FromDocument => new Credential(member.Id, type,
                        today.AddDays(daysLeft - 730), today.AddDays(daysLeft), $"DOC-{i:D4}-{type}"),
                    ValidityRule.MonthsAfterIssue m => new Credential(member.Id, type,
                        Min(today, today.AddDays(daysLeft + 1).AddMonths(-m.Months))),
                    ValidityRule.Seasonal => new Credential(member.Id, type,
                        today.AddDays(-random.Next(10, 120))),
                    _ => new Credential(member.Id, type, today.AddYears(-random.Next(1, 10)))
                });
            }
        }

        return (staff, credentials);
    }

    // A credential can't have been issued in the future; cap it at today.
    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;
}
