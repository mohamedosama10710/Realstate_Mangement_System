# Security Audit Report — feat/auth-email (US-01 Part 1)

**Scope**: Authentication endpoints (`/api/v1/auth/*`), JWT handling, CSRF, cookie security, lockout, rate limiting.
**Status**: Reviewed — fixes applied and verified.

---

## Findings

### Critical: JWT signing key mismatch (FIXED)
- **Location**: `src/Modules/Identity/Identity.Infrastructure/DependencyInjection.cs` (JWT validation registration)
- **Finding**: `JWT_SIGNING_KEY` was read at service registration time, but `JwtTokenGenerator` read it at token generation time. With layered configuration (.env + env vars + in-memory test overrides), the two reads could resolve different values, causing `IDX10517: Signature validation failed` and `/me` returning 401.
- **Impact**: All authenticated requests fail (complete auth breakage).
- **Fix**: Switched validation to `IssuerSigningKeyResolver` that reads `JWT_SIGNING_KEY` from live configuration at validation time, matching `JwtTokenGenerator`'s read-at-use behavior.

### High: CSRF bypass via missing X-CSRF-TOKEN header (FIXED)
- **Location**: `src/Api/Controllers/AuthController.cs:120-124` (`ValidateCsrfTokenAsync`)
- **Finding**: `IAntiforgery.ValidateRequestAsync` alone permits requests that have neither the antiforgery cookie nor the `X-CSRF-TOKEN` header (e.g. JSON POST with no cookie at all), bypassing CSRF protection entirely.
- **Impact**: Unauthenticated/cross-origin state-changing requests could proceed without CSRF token.
- **Fix**: Added explicit `X-CSRF-TOKEN` header presence check before `ValidateRequestAsync`; throws `UnauthorizedAccessException` if missing. Mapped `UnauthorizedAccessException` → HTTP 403 in `ProblemDetailsExceptionHandler`.

### Medium: Exception handler returns 500 for all exceptions (FIXED)
- **Location**: `src/Api/Middlewares/ProblemDetailsExceptionHandler.cs:16-37`
- **Finding**: All unhandled exceptions mapped to 500, including CSRF failures which should be 403.
- **Impact**: Clients cannot distinguish client errors (403) from server errors (500).
- **Fix**: `UnauthorizedAccessException` now maps to 403 Forbidden with title "CSRF token missing."

### Low: Test-only vulnerable transitive package (noted)
- **Location**: `tests/Api.Tests/Api.Tests.csproj` (transitive via Testcontainers → SSH.NET 2024.1.0)
- **Finding**: SSH.NET 2024.1.0 has two High-severity advisories (GHSA-q939-rpr3-3284, GHSA-mggc-4xg6-vcxf). It is a test-project transitive dependency only, not used in production code paths.
- **Impact**: Low — not in the API host; not exposed to user input.
- **Fix**: Track for upgrade when Testcontainers/Microsoft dependencies resolve it.

---

## Verified Security Controls

| Control | Implementation | Status |
|---------|---------------|--------|
| JWT lifetime | 15 minutes (`JwtTokenGenerator.cs`) | Verified |
| JWT algorithm | `HmacSha256` only (`ValidAlgorithms`) | Verified |
| JWT key min length | >= 32 bytes fail-startup validation | Verified |
| Clock skew | 30 seconds | Verified |
| Access token cookie | `HttpOnly`, `SameSite=Strict`, `Secure` conditional on HTTPS | Verified |
| Antiforgery cookie | `HttpOnly`, `X-CSRF-TOKEN` header name | Verified |
| CSRF validation | Explicit header check + `ValidateRequestAsync` | Verified |
| Lockout | `CheckPasswordSignInAsync(lockoutOnFailure: true)`, 5 attempts / 15 min | Verified |
| Rate limiting | IP-partitioned fixed window, 10 req/min | Verified |
| Input validation | FluentValidation in `Identity.Core` | Verified |
| Password policy | Length 8, unique email, digit/lowercase/uppercase/non-alphanumeric | Verified |
| No secrets in code | JWT key via configuration only; `.env` is gitignored | Verified |

---

## Tests Passing (8/8)
All `AuthIntegrationTests` pass against the locally running SQL Server container.
