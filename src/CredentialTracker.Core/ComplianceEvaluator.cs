namespace CredentialTracker.Core;

/// <summary>Works out each staff member's compliance on a given date. Pure and deterministic.</summary>
public sealed class ComplianceEvaluator(RequirementPolicy policy)
{
    public ComplianceReport Evaluate(StaffMember staff, IEnumerable<Credential> credentials, DateOnly asOf)
    {
        var held = credentials.Where(c => c.StaffId == staff.Id).ToList();
        var results = new List<RequirementResult>();

        foreach (var (type, rule) in policy.For(staff.Role))
        {
            var validities = held
                .Where(c => c.Type == type && c.IssuedOn <= asOf)
                .Select(rule.ValidUntil)
                .ToList();

            // If several documents exist (renewals), the one valid longest wins;
            // a document that never expires beats any dated one.
            var hasAny = validities.Count > 0;
            var best = validities.Any(v => v is null) ? null : validities.Max();
            results.Add(Classify(type, rule, hasAny, best, asOf));
        }

        var overall = results.Any(r => r.Status is RequirementStatus.Expired or RequirementStatus.Missing)
            ? OverallStatus.NonCompliant
            : results.Any(r => r.Status == RequirementStatus.ExpiringSoon)
                ? OverallStatus.AtRisk
                : OverallStatus.Compliant;

        return new ComplianceReport(staff, asOf, overall, results);
    }

    private RequirementResult Classify(CredentialType type, ValidityRule rule, bool hasAny, DateOnly? validUntil, DateOnly asOf)
    {
        if (!hasAny)
        {
            return new RequirementResult(type, RequirementStatus.Missing, null, null, rule.Describe());
        }

        if (validUntil is null)
        {
            return new RequirementResult(type, RequirementStatus.Compliant, null, null, rule.Describe());
        }

        var days = validUntil.Value.DayNumber - asOf.DayNumber;
        var status = days < 0
            ? RequirementStatus.Expired
            : days <= policy.WarningDays
                ? RequirementStatus.ExpiringSoon
                : RequirementStatus.Compliant;

        return new RequirementResult(type, status, validUntil, days, rule.Describe());
    }
}
