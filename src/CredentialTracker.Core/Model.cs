namespace CredentialTracker.Core;

public enum StaffRole
{
    RegisteredNurse,
    Physician,
    LabTechnician,
    ClinicalStudent
}

public enum CredentialType
{
    NursingLicense,
    MedicalLicense,
    BlsCertification,
    AclsCertification,
    TbTest,
    HepatitisBSeries,
    MmrImmunity,
    InfluenzaVaccine,
    BackgroundCheck
}

public enum RequirementStatus
{
    Compliant,
    ExpiringSoon,
    Expired,
    Missing
}

public enum OverallStatus
{
    /// <summary>Every requirement is met with time to spare.</summary>
    Compliant,

    /// <summary>Currently allowed to work, but something expires within the warning window.</summary>
    AtRisk,

    /// <summary>Something is expired or missing: should not be scheduled for patient care.</summary>
    NonCompliant
}

public sealed record StaffMember(string Id, string Name, StaffRole Role, string Department);

/// <summary>A document on file, e.g. a licence card or a vaccination record.</summary>
public sealed record Credential(
    string StaffId,
    CredentialType Type,
    DateOnly IssuedOn,
    DateOnly? ExpiresOn = null,
    string? DocumentReference = null);

public sealed record RequirementResult(
    CredentialType Type,
    RequirementStatus Status,
    DateOnly? ValidUntil,
    int? DaysRemaining,
    string Rule);

public sealed record ComplianceReport(
    StaffMember Staff,
    DateOnly AsOf,
    OverallStatus Overall,
    IReadOnlyList<RequirementResult> Requirements);
