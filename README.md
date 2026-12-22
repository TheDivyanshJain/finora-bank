# Finora Bank

A simulated retail net-banking platform built as microservices on .NET 10. All money and customers are fictional.

## Services

| Project | Purpose | Local URL |
|---|---|---|
| `src/FinoraBank.Auth.Api` | Registration, sign-in, JWT access tokens, rotating refresh tokens | http://localhost:5178 |
| `src/FinoraBank.Accounts.Api` | Accounts, deposits, paginated statements, transfer requests, outbox worker | http://localhost:5295 |
| `src/FinoraBank.Admin` | MVC back-office portal for bank staff | http://localhost:5290 |
| `src/FinoraBank.Ledger` | Shared ledger library: data model, migrations, transfer processor, outbox dispatcher | |
| `src/FinoraBank.Ledger.Functions` | Azure Function with a Service Bus trigger that moves the money for each transfer | |
| `src/FinoraBank.Web` | React 19, Redux Toolkit (RTK Query), Material UI, Vite | http://localhost:5173 |
| `src/FinoraBank.Common` | Shared JWT validation, claim and role names | |
| `tests/FinoraBank.Tests` | Integration and unit tests (xUnit, SQLite in memory) | |

## Security features so far

- Passwords hashed by ASP.NET Core Identity, with a 10-character complexity policy.
- Account lockout for 15 minutes after 5 failed sign-ins; unknown email and wrong password return the same response.
- Access tokens live 15 minutes and the browser keeps them in memory only. Refresh tokens travel in an `HttpOnly`, `SameSite=Strict` cookie scoped to `/api/v1/auth`, are stored only as SHA-256 hashes, rotate on every use, and a replayed token ends every session of that user.
- The web app signs the customer out after 5 minutes without activity and validates forms before calling the server.
- Rate limiting on register, login and refresh.
- Every account query is filtered by the token's user id, so another customer's account returns 404.
- Balances are kept in paise and changed with one atomic SQL `UPDATE`; deposits accept an `Idempotency-Key` header so a retry never credits twice.
- Account numbers are masked in list responses.
- The signing key is never in the repository; the services refuse to start without one of at least 32 bytes.

## Two-step verification, back office and audit

- **MFA:** authenticator-app codes (TOTP) with eight single-use recovery codes. With MFA on, the password step returns only a 5-minute MFA token that no API accepts as an access token. Wrong codes count towards account lockout, and switching MFA on ends sessions opened with just a password.
- **Back office:** `src/FinoraBank.Admin` is an ASP.NET Core MVC portal on http://localhost:5290. Admins can unlock sign-ins and freeze or unfreeze accounts (a reason is required); tellers can only read. The APIs enforce the roles, not just the portal. MFA is supported for staff but not forced.
- **Audit log:** sign-ins, MFA changes, lockouts, token replay, account opening, deposits, transfers and admin actions are written as insert-only rows. The application never updates or deletes them; database permissions that enforce that are not set up.

To create the first admin in Development:

```powershell
dotnet user-secrets set "Seed:AdminEmail" "<email>" --project src/FinoraBank.Auth.Api
dotnet user-secrets set "Seed:AdminPassword" "<strong password>" --project src/FinoraBank.Auth.Api
dotnet run --launch-profile http --project src/FinoraBank.Admin
```

## Containers, Kubernetes and CI/CD

Run everything in Docker (development only, plain HTTP). Copy `.env.example` to `.env`, fill it in, then:

```powershell
docker compose up --build
```

The web app is on http://localhost:8080 and the back office on http://localhost:5290. One-shot containers apply the database migrations (`--migrate`) before the APIs start. Without Service Bus the Accounts API processes transfers itself, so the Function is not part of Compose.

- **Kubernetes** (`k8s/`, applied with `kubectl apply -k k8s`): non-root pods with read-only file systems, liveness and readiness probes, migration Jobs and a TLS ingress. SQL Server is external; secrets are created separately from `k8s/secret.example.yaml`. Replace the example host names first.
- **Pipeline** (`.github/workflows/ci.yml`): build and tests, NuGet and npm vulnerability checks, secret scanning, CodeQL, image build and scan, then publishing to GitHub Container Registry. Deployment is off until `DEPLOY_ENABLED` is set.
- **Limits:** the sign-in rate limit is counted per pod, the back office runs as one replica, and the Function has no container image or manifests: it is meant to be deployed to Azure Functions as a package. Its code is still built with the solution in the pipeline.
- **Not yet run:** the images, the manifests and the pipeline have not been executed.

## Monitoring and performance

**Application Insights.** Set `APPLICATIONINSIGHTS_CONNECTION_STRING` and the services send requests, SQL dependencies, logs and metrics, including `finorabank.transfers` and `finorabank.transfer.settlement`. Without it nothing is sent. Traces are sampled by default, so count with metrics rather than request rows. Checked against a local stand-in for the ingestion endpoint; not yet against Azure, and the Function's telemetry has not been run.

**Load test.** `tests/FinoraBank.LoadTest` drives running APIs, then checks that balances still add up. Raise `RateLimiting__LoginPermitPerMinute` on the Auth API first.

```powershell
dotnet run -c Release --project tests/FinoraBank.LoadTest -- http://localhost:5178 http://localhost:5295 50 25 20
```

Measured on a laptop (i7-1355U, 16 GB) with the APIs, SQL Server LocalDB and the load generator all on it: 50 users, 25 concurrent callers, 20 s per scenario, no request errors. The two figures are two runs on battery, which shows how much this machine varies.

| Scenario | Requests/s | p95 ms |
|---|---|---|
| List accounts | 2,140 / 4,721 | 31 / 9 |
| Statement | 1,620 / 2,860 | 32 / 14 |
| Sign in | 48 / 50 | 706 / 687 |
| Request transfer | 574 / 612 | 79 / 73 |

**Transfer settlement.** The first load test showed the outbox worker publishing 20 messages a second: after 10 minutes 4,054 of 16,439 transfers were still pending. It now takes bigger batches, publishes several at once and continues while batches are full.

| | Before | After |
|---|---|---|
| Average settlement rate | about 20/s | about 300/s |
| p95 wait, callers flat out | 576 s | about 20 s |
| p95 wait, one caller (~150 transfers/s) | not measured | 0.8 s |

After every run with the fix, all accepted transfers completed, each had one debit and one equal credit, and balances equalled deposits.

Tune with `Outbox:BatchSize` (100) and `Outbox:MaxParallel` (8).

**Known issue.** The daily transfer limit is checked before the transfer is saved, without a lock, so simultaneous requests from one customer could exceed it. Balances are not affected.

## How a transfer works

1. `POST /api/v1/transfers` validates the request and saves the transfer as `Pending` together with an outbox message, in one database transaction, then answers `202 Accepted`.
2. The outbox worker publishes each saved message to the `transfers` queue on Azure Service Bus. A message that fails to send stays in the table and is retried.
3. The `ProcessTransfer` Azure Function receives the message and calls the transfer processor, which debits and credits both accounts and writes a debit and a credit ledger entry in one transaction.
4. The web app polls `GET /api/v1/transfers/{id}` until the transfer is `Completed` or `Failed`.

Delivery is at least once, so the processor is idempotent: a second delivery of the same message changes nothing. Accounts are always updated in the same order, so two opposite transfers cannot deadlock. A customer can transfer at most ₹2,00,000 a day.

Without `ServiceBus:ConnectionString` the Accounts API runs the same processor in-process, so the whole flow works locally with no Azure resources. To use Azure, create a Service Bus namespace with a `transfers` queue (duplicate detection on), set `ServiceBus:ConnectionString` for the Accounts API, and run the Function with the settings in `src/FinoraBank.Ledger.Functions/local.settings.example.json`.

## Run locally

Requires the .NET 10 SDK and SQL Server LocalDB.

```powershell
dotnet tool restore
dotnet user-secrets set "Jwt:SigningKey" "<same random 32+ byte value>" --project src/FinoraBank.Auth.Api
dotnet user-secrets set "Jwt:SigningKey" "<same random 32+ byte value>" --project src/FinoraBank.Accounts.Api
dotnet run --launch-profile http --project src/FinoraBank.Auth.Api
dotnet run --launch-profile http --project src/FinoraBank.Accounts.Api
npm --prefix src/FinoraBank.Web install
npm --prefix src/FinoraBank.Web run dev
```

In Development each service applies its own migrations on start.

## Test

```powershell
dotnet test
npm --prefix src/FinoraBank.Web test
```

## API

| Method | Route | Notes |
|---|---|---|
| POST | `/api/v1/auth/register` | `email`, `password`, `fullName` |
| POST | `/api/v1/auth/login` | Returns `accessToken`, `expiresAtUtc`; sets the refresh cookie |
| POST | `/api/v1/auth/refresh` | Rotates the refresh cookie |
| POST | `/api/v1/auth/logout` | Revokes the refresh token and clears the cookie |
| GET | `/api/v1/auth/me` | Current profile and roles |
| GET | `/api/v1/accounts` | The caller's accounts |
| POST | `/api/v1/accounts` | `type`: `Savings` or `Current` |
| GET | `/api/v1/accounts/{id}` | Account detail |
| POST | `/api/v1/accounts/{id}/deposits` | `amount`, optional `description`, optional `Idempotency-Key` header |
| GET | `/api/v1/accounts/{id}/transactions` | `page`, `pageSize` (max 100), `fromUtc`, `toUtc` |
| POST | `/api/v1/transfers` | `fromAccountId`, `toAccountNumber`, `amount`, optional `description`; `Idempotency-Key` header required; answers 202 |
| GET | `/api/v1/transfers/{id}` | Transfer status: `Pending`, `Completed` or `Failed` with a reason |

## Roadmap

1. Auth service and Accounts API (done)
2. React, Redux Toolkit and Material UI front end with sign-in and dashboard (done)
3. Transfers over Azure Service Bus with a ledger Azure Function (done; the Service Bus path is not yet run against Azure)
4. MFA, admin MVC portal and audit log (done)
5. Docker, Kubernetes and a CI/CD pipeline with security scans (written, not yet run)
6. Application Insights and load-test numbers (done locally; telemetry not yet sent to Azure)
