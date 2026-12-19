using System.Text.Json.Serialization;
using CredentialTracker.Api;
using CredentialTracker.Core;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(RequirementPolicy.Default());
builder.Services.AddSingleton<ComplianceEvaluator>();
builder.Services.AddSingleton(new ReminderPlanner());
builder.Services.AddSingleton<INotificationSender, LoggingNotificationSender>();
builder.Services.AddSingleton<ICredentialStore>(sp =>
{
    var today = Today(sp.GetRequiredService<TimeProvider>());
    var (staff, credentials) = SeedData.Generate(today);
    return new InMemoryCredentialStore(staff, credentials);
});
builder.Services.AddSingleton<ExpiryScanner>();
builder.Services.AddHostedService<DailyExpiryScanService>();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));

app.MapGet("/api/staff/{staffId}/compliance", (string staffId, DateOnly? asOf, ICredentialStore store, ComplianceEvaluator evaluator, TimeProvider clock) =>
    store.FindStaff(staffId) is { } member
        ? Results.Ok(evaluator.Evaluate(member, store.CredentialsFor(staffId), asOf ?? Today(clock)))
        : Results.NotFound());

app.MapGet("/api/compliance/summary", (DateOnly? asOf, ICredentialStore store, ComplianceEvaluator evaluator, TimeProvider clock) =>
{
    var date = asOf ?? Today(clock);
    var reports = store.Staff().Select(s => evaluator.Evaluate(s, store.CredentialsFor(s.Id), date)).ToList();

    return Results.Ok(new
    {
        asOf = date,
        totals = CountByStatus(reports),
        departments = reports
            .GroupBy(r => r.Staff.Department)
            .OrderBy(g => g.Key)
            .Select(g => new { department = g.Key, staff = g.Count(), statuses = CountByStatus(g) })
    });
});

app.MapGet("/api/compliance/expiring", (int? withinDays, DateOnly? asOf, ICredentialStore store, ComplianceEvaluator evaluator, TimeProvider clock) =>
{
    var date = asOf ?? Today(clock);
    var window = Math.Clamp(withinDays ?? 30, 0, 365);

    var items = store.Staff()
        .Select(s => evaluator.Evaluate(s, store.CredentialsFor(s.Id), date))
        .SelectMany(r => r.Requirements
            .Where(q => q.DaysRemaining is { } d && d <= window || q.Status == RequirementStatus.Missing)
            .Select(q => new
            {
                staffId = r.Staff.Id,
                name = r.Staff.Name,
                department = r.Staff.Department,
                credential = q.Type,
                status = q.Status,
                validUntil = q.ValidUntil,
                daysRemaining = q.DaysRemaining
            }))
        .OrderBy(i => i.daysRemaining ?? int.MinValue)
        .ToList();

    return Results.Ok(new { asOf = date, withinDays = window, count = items.Count, items });
});

app.MapPost("/api/staff/{staffId}/credentials", (string staffId, NewCredential body, ICredentialStore store, RequirementPolicy policy, TimeProvider clock) =>
{
    var member = store.FindStaff(staffId);
    if (member is null)
    {
        return Results.NotFound();
    }

    var errors = new Dictionary<string, string[]>();
    var rule = policy.For(member.Role).Where(r => r.Type == body.Type).Select(r => r.Rule).FirstOrDefault();
    if (rule is null)
    {
        errors["type"] = [$"{body.Type} is not required for role {member.Role}."];
    }

    if (body.IssuedOn > Today(clock))
    {
        errors["issuedOn"] = ["Issue date cannot be in the future."];
    }

    if (rule is ValidityRule.FromDocument && body.ExpiresOn is null)
    {
        errors["expiresOn"] = [$"{body.Type} needs the expiry date printed on the document."];
    }

    if (body.ExpiresOn is { } expires && expires <= body.IssuedOn)
    {
        errors["expiresOn"] = ["Expiry date must be after the issue date."];
    }

    if (errors.Count > 0)
    {
        return Results.ValidationProblem(errors);
    }

    store.AddCredential(new Credential(staffId, body.Type, body.IssuedOn, body.ExpiresOn, body.DocumentReference));
    return Results.Created($"/api/staff/{staffId}/compliance", null);
});

app.MapPost("/api/jobs/expiry-scan", async (ExpiryScanner scanner, TimeProvider clock, CancellationToken ct) =>
    Results.Ok(await scanner.RunOnceAsync(Today(clock), ct)));

app.Run();

static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

static object CountByStatus(IEnumerable<ComplianceReport> reports)
{
    var list = reports.ToList();
    return new
    {
        compliant = list.Count(r => r.Overall == OverallStatus.Compliant),
        atRisk = list.Count(r => r.Overall == OverallStatus.AtRisk),
        nonCompliant = list.Count(r => r.Overall == OverallStatus.NonCompliant)
    };
}

public sealed record NewCredential(CredentialType Type, DateOnly IssuedOn, DateOnly? ExpiresOn, string? DocumentReference);

public partial class Program;
