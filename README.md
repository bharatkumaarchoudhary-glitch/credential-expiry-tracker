# Healthcare Credential Expiry Tracker

A .NET 8 service that tracks staff licences, certifications and immunisations in a hospital,
shows who is compliant today (or on any future date), and sends expiry reminders at 60, 30, 7
and 0 days, each one exactly once.

Every hospital has to answer two questions daily: *can this person be put on the rota today?*
and *whose documents run out next?* This service answers both from one rules engine.

## What it does

- **Role-based requirements.** A registered nurse needs a nursing licence, BLS, an annual TB
  test, hepatitis B and MMR immunity, a seasonal flu vaccine and a background check every three
  years. A physician needs a medical licence, BLS and ACLS. Each role has its own list.
- **Four kinds of validity,** because real credentials expire differently:

  | Rule | Example | Valid until |
  |---|---|---|
  | Date on the document | Nursing licence, BLS card | The printed expiry date |
  | Months after issue | TB test (12), background check (36) | Issue date + N months − 1 day |
  | Lifetime | Completed hepatitis B series | Never expires |
  | Seasonal | Flu vaccine | 31 March of its season (a shot in October 2026 or February 2027 both cover until 31 March 2027) |

- **Clear status per person.** `Compliant`; `AtRisk` (something expires within 30 days);
  `NonCompliant` (something is expired or missing, so do not schedule for patient care).
- **Renewals just work.** Add the new document and the newest valid one counts.
- **Reminders that never double-send.** Each reminder has a stable key (person, credential,
  expiry date, threshold). The daily job can run twice or crash half-way, and nobody gets the
  same email twice. A renewal changes the expiry date, so the reminder cycle starts fresh.
- **Failed sends are retried.** A reminder is only marked as sent after the send succeeds.
- **Look ahead.** `?asOf=2027-04-01` answers "who will be non-compliant when the flu season
  rolls over?" before the rota is published.
- **No personal data in logs.** Reminders log staff IDs and credential types, never names.

## Architecture

```mermaid
flowchart LR
    API[Minimal API] --> E[ComplianceEvaluator]
    Job[Daily scan<br/>BackgroundService + PeriodicTimer] --> S[ExpiryScanner]
    S --> E
    S --> P[ReminderPlanner]
    S --> N[INotificationSender<br/>email / SMS]
    E --> R[RequirementPolicy<br/>rules per role]
    API --> DB[(ICredentialStore)]
    S --> DB
```

The rules (`RequirementPolicy`, `ComplianceEvaluator`, `ReminderPlanner`) are pure and take the
date as input, so every rule is unit-tested without clocks or databases. Time comes from
`TimeProvider`; storage and notifications sit behind interfaces with in-memory and logging
implementations.

## Run it

Requirements: .NET 8 SDK.

```bash
dotnet test                                     # 25 tests
dotnet run --project src/CredentialTracker.Api  # http://localhost:5299
```

The service starts with 200 synthetic staff across five departments, generated relative to
today: mostly compliant, with some expiring, expired and missing credentials. The reminder job
runs once at start-up. Try the requests in `src/CredentialTracker.Api/requests.http`.

```bash
curl http://localhost:5299/api/compliance/summary
```

```json
{
  "asOf": "2026-12-19",
  "totals": { "compliant": 159, "atRisk": 28, "nonCompliant": 13 },
  "departments": [
    { "department": "Emergency", "staff": 45, "statuses": { "compliant": 30, "atRisk": 8, "nonCompliant": 7 } }
  ]
}
```

Output from 19 December 2026 (trimmed to one department). The numbers change with the run
date, because the sample data is generated relative to today.

## Endpoints

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/compliance/summary?asOf=` | Totals and per-department counts |
| GET | `/api/compliance/expiring?withinDays=30&asOf=` | Everything expiring in the window, plus anything missing |
| GET | `/api/staff/{id}/compliance?asOf=` | One person's requirements and status |
| POST | `/api/staff/{id}/credentials` | Record a new or renewed credential (validated against the role) |
| POST | `/api/jobs/expiry-scan` | Run the reminder job now |

## Project layout

```
src/CredentialTracker.Core   rules, evaluator, reminder planner, scanner, in-memory store
src/CredentialTracker.Api    minimal API, daily background job, seed data
tests/CredentialTracker.Tests  xUnit tests
```

## Roadmap

- PostgreSQL store, with a unique index on the reminder key so idempotency holds across instances
- Email and SMS senders; escalation to the department manager at 7 days
- Requirement policy loaded from configuration per facility
- Document upload with expiry dates read from the scanned document for review

## Author

Bharat Kumar Choudhary · [Zerolock Systems](https://zerolocksystems.help) · hello@zerolocksystems.help

## License

MIT
