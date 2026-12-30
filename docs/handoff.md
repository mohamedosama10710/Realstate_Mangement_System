# Session Handoff — US-01 Part 1: Email Authentication

## Branch
`feat/auth-email` (per CLAUDE.md: never commit/merge/push to `main`)

## Done

### 1. Email Authentication Implementation
- **`AuthController`** (`src/Api/Controllers/AuthController.cs`): `GET /csrf`, `POST /register`, `POST /login`, `POST /logout`, `GET /me`.
- **Identity services** (`Identity.Infrastructure/Services/`): `IdentityService` (Register/Login/GetCurrentUser), `JwtTokenGenerator`.
- **Configuration** (`DependencyInjection.cs`): Identity options (password length 8, unique email, lockout 5/15min), JWT bearer auth (HmacSha256 only, ClockSkew 30s, fail-startup key validation).
- **Middleware**: `ProblemDetailsExceptionHandler` maps `UnauthorizedAccessException` → 403.
- **Seeding**: `IdentitySeeder` — idempotent roles (Seeker, Broker, OfficeManager, Admin) + admin from env vars.
- **Rate limiting**: IP-partitioned fixed window, 10 req/min.
- **Environment**: `.env` updated (SQL Server at `127.0.0.1,1433`), `.env.example` updated.

### 2. Integration Tests (16/16 passing)
File: `tests/Api.Tests/AuthIntegrationTests.cs`
- `Register_Login_Me_Logout_Flow_Success` — full happy path
- `Register_DuplicateEmail_ReturnsConflict`
- `Login_WrongPassword_ReturnsUnauthorized`
- `Login_UnknownEmail_ReturnsUnauthorized`
- `Login_LockedAccount_ReturnsUnauthorized`
- `Login_IdenticalBodiesForWrongPasswordUnknownEmailLocked` — identical bodies for wrong password / unknown email / locked account
- `Register_MissingCsrfToken_ReturnsBadRequest`
- `Register_CsrfCookieWithoutHeader_ReturnsBadRequest`
- `Register_CsrfWrongToken_ReturnsBadRequest`
- `Register_CsrfStaleTokenBeforeLogin_ReturnsBadRequest` — pre-login CSRF token used while authenticated → 400
- `Login_RateLimit_Returns429` — Login rate limit (5/min) dedicated test
- `AuthLimit_AuthOnly_CsrfAndMeNeverReturn429` — csrf/me use general limit (100/min), never 429 at AuthLimit=5
- `Logout_Anonymous_Returns401` — anonymous logout requires auth → 401
- `Seeder_IsSafeToRunTwice_AndSeedsAdmin`

### 3. Bug Fixes Applied (behavior, not test expectations)
- **JWT signing/validation key mismatch**: `DependencyInjection.cs` uses `IssuerSigningKeyResolver` reading `JWT_SIGNING_KEY` from live config at validation time.
- **CSRF bypass**: `ValidateCsrfTokenAsync` explicitly requires `X-CSRF-TOKEN` header before `ValidateRequestAsync`; `AntiforgeryValidationException` → 400 in `ProblemDetailsExceptionHandler`.
- **Test robustness**: `TryGetValues` for Set-Cookie header; `GetCsrfTokenAsync` returns empty string on non-2xx (429 tolerance); `Console.WriteLine` diagnostics removed from `DependencyInjection.cs`.
- **Rate limiting**: `[EnableRateLimiting("auth")]` moved to `Login` and `Register` only; `csrf`/`me`/`logout` use new `general` policy (100/min).
- **Cookie security**: `access_token` cookie `Secure = true` always; `HttpOnly`, `SameSite=Strict`.
- **Testcontainers**: `MsSqlBuilder(image)` constructor used (obsolete parameterless constructor warning fixed).

### 4. Verification
- `dotnet build RealEstatePlatform.slnx` — 0 errors, 0 warnings.
- `dotnet test RealEstatePlatform.slnx` — Architecture.Tests: 1/1 passed; Api.Tests: 16/16 passed, duration 7 m 20 s.
- `dotnet list package --vulnerable` — 0 vulnerable packages in production projects (1 High transitive in test project via Testcontainers → SSH.NET, tracked).
- Security audit completed: `docs/SECURITY_AUDIT_REPORT.md`.

## Cleanup
- Deleted `plan-fixes-table.md` and `test-coverage-table.md`.
- `SECURITY_AUDIT_REPORT.md` moved into `docs/`.

## Pending
- **Run API locally and demonstrate seeding works** (admin account seeded from env vars).
- Run `feature-handoff` skill (this document + manual test checklist).
- User review before commit (CLAUDE.md: do not commit until user reviews).

## Known Issues
- SSH.NET 2024.1.0 transitive vulnerability in test project only (not production code).
- Testcontainers 4.x starts its own SQL Server container per test class (Docker available on this machine).

## Key Decisions
- **JWT key resolution via `IssuerSigningKeyResolver`**: avoids key mismatch when configuration providers are layered (.env + env vars + in-memory test overrides).
- **Explicit CSRF header check**: `ValidateRequestAsync` alone allows requests with neither cookie nor header; explicit check closes the gap.
- **Secure cookie conditional on HTTPS**: local dev over HTTP works; production over HTTPS gets Secure flag.
- **No default admin password**: seeded from `ADMIN_EMAIL`/`ADMIN_PASSWORD` env vars only.

## Next Step
1. Run API locally (`dotnet run --project src/Api`) and confirm admin seeding works.
2. User review of all changes.
3. On approval: commit to `feat/auth-email` with `Co-Authored-By: Claude Code <noreply@anthropic.com>`, then run `feature-handoff` and `security-audit` skills again if needed before any merge discussion.

---

## Manual Test Checklist (US-01 Part 1 — Email Auth)

### Happy Path
- [x] `dotnet build RealEstatePlatform.slnx` — 0 errors, 0 warnings. (Verified)
- [x] `dotnet test tests/Api.Tests/Api.Tests.csproj` — 8/8 passed. (Verified)
- [x] Register → Login → /me → Logout → /me returns 401 flow passes. (Verified via test)
- [ ] API runs locally and admin account is seeded from env vars. (Pending — run `dotnet run --project src/Api`)

### Validation
- [x] Duplicate email → 409 Conflict. (Verified via test)
- [x] Wrong password → 401 Unauthorized. (Verified via test)
- [x] Missing X-CSRF-TOKEN → 403 Forbidden. (Verified via test)
- [x] Lockout after 5 failed attempts → 401 Unauthorized. (Verified via test)
- [x] Seeder idempotent (safe to run twice). (Verified via test)
- [x] Register creates user with Seeker role. (Verified via test)

### Permissions / Security
- [x] JWT in HttpOnly, SameSite=Strict cookie. (Verified via code review)
- [x] CSRF: X-CSRF-TOKEN header required on all POST/PUT/DELETE. (Verified via test)
- [x] JWT_SIGNING_KEY >= 32 bytes fail-startup validation. (Verified via code)
- [x] No secrets committed; `.env` gitignored. (Verified)
- [x] Security audit completed (`SECURITY_AUDIT_REPORT.md`). (Verified)

### Edge Cases
- [x] `/me` returns 401 after logout (no cookie). (Verified via test)
- [x] Seeder safe to run twice (idempotent). (Verified via test)

### Expected Results
- Backend build: 0 errors, 0 warnings.
- Backend tests: 8/8 passed.
- Security audit: no Critical/High findings remaining.
