namespace CredentialTracker.Core;

/// <summary>Decides until when a credential counts as valid.</summary>
public abstract record ValidityRule
{
    /// <returns>The last valid day, or <c>null</c> if it never expires.</returns>
    public abstract DateOnly? ValidUntil(Credential credential);

    public abstract string Describe();

    /// <summary>The expiry printed on the document itself (licences, certification cards).</summary>
    public sealed record FromDocument : ValidityRule
    {
        public override DateOnly? ValidUntil(Credential credential) =>
            credential.ExpiresOn ?? throw new InvalidOperationException(
                $"{credential.Type} for {credential.StaffId} needs an expiry date.");

        public override string Describe() => "expiry date on the document";
    }

    /// <summary>Valid for a fixed number of months after issue (e.g. annual TB test).</summary>
    public sealed record MonthsAfterIssue(int Months) : ValidityRule
    {
        public override DateOnly? ValidUntil(Credential credential) => credential.IssuedOn.AddMonths(Months).AddDays(-1);

        public override string Describe() => $"{Months} months from issue";
    }

    /// <summary>Never expires once complete (e.g. a finished hepatitis B series).</summary>
    public sealed record Lifetime : ValidityRule
    {
        public override DateOnly? ValidUntil(Credential credential) => null;

        public override string Describe() => "does not expire";
    }

    /// <summary>
    /// Valid until the end of the season it was given for. With the default 31 March end,
    /// a flu shot from October 2026 or February 2027 is valid until 31 March 2027.
    /// </summary>
    public sealed record Seasonal(int EndMonth = 3, int EndDay = 31) : ValidityRule
    {
        public override DateOnly? ValidUntil(Credential credential)
        {
            var endThisYear = new DateOnly(credential.IssuedOn.Year, EndMonth, EndDay);
            return credential.IssuedOn <= endThisYear ? endThisYear : endThisYear.AddYears(1);
        }

        public override string Describe() => $"seasonal, until {new DateOnly(2000, EndMonth, EndDay):d MMMM}";
    }
}

/// <summary>What each role must hold, and how long each credential lasts.</summary>
public sealed class RequirementPolicy
{
    private readonly Dictionary<StaffRole, IReadOnlyList<(CredentialType Type, ValidityRule Rule)>> _byRole;

    public RequirementPolicy(Dictionary<StaffRole, IReadOnlyList<(CredentialType, ValidityRule)>> byRole, int warningDays = 30)
    {
        _byRole = byRole;
        WarningDays = warningDays;
    }

    /// <summary>Requirements within this many days of expiry are reported as expiring soon.</summary>
    public int WarningDays { get; }

    public IReadOnlyList<(CredentialType Type, ValidityRule Rule)> For(StaffRole role) =>
        _byRole.TryGetValue(role, out var list) ? list : Array.Empty<(CredentialType, ValidityRule)>();

    /// <summary>A typical acute-care hospital policy. Real policies come from the compliance team.</summary>
    public static RequirementPolicy Default()
    {
        ValidityRule document = new ValidityRule.FromDocument();
        ValidityRule annual = new ValidityRule.MonthsAfterIssue(12);
        ValidityRule threeYears = new ValidityRule.MonthsAfterIssue(36);
        ValidityRule lifetime = new ValidityRule.Lifetime();
        ValidityRule fluSeason = new ValidityRule.Seasonal();

        return new RequirementPolicy(new()
        {
            [StaffRole.RegisteredNurse] =
            [
                (CredentialType.NursingLicense, document),
                (CredentialType.BlsCertification, document),
                (CredentialType.TbTest, annual),
                (CredentialType.HepatitisBSeries, lifetime),
                (CredentialType.MmrImmunity, lifetime),
                (CredentialType.InfluenzaVaccine, fluSeason),
                (CredentialType.BackgroundCheck, threeYears)
            ],
            [StaffRole.Physician] =
            [
                (CredentialType.MedicalLicense, document),
                (CredentialType.BlsCertification, document),
                (CredentialType.AclsCertification, document),
                (CredentialType.TbTest, annual),
                (CredentialType.InfluenzaVaccine, fluSeason),
                (CredentialType.BackgroundCheck, threeYears)
            ],
            [StaffRole.LabTechnician] =
            [
                (CredentialType.TbTest, annual),
                (CredentialType.HepatitisBSeries, lifetime),
                (CredentialType.InfluenzaVaccine, fluSeason),
                (CredentialType.BackgroundCheck, threeYears)
            ],
            [StaffRole.ClinicalStudent] =
            [
                (CredentialType.TbTest, annual),
                (CredentialType.HepatitisBSeries, lifetime),
                (CredentialType.MmrImmunity, lifetime),
                (CredentialType.InfluenzaVaccine, fluSeason),
                (CredentialType.BackgroundCheck, threeYears)
            ]
        });
    }
}
