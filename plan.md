# Plan: US-01 Part 1 — Register, Login, Logout (Email Auth)

## Branch
`feat/auth-email`

---

## 1. Objectives
- Email-only authentication using ASP.NET Core Identity in the **Identity module**.
- Public registration creates a **Seeker** role only (returns 201, no auto-login).
- Seed roles and idempotent Admin account from env vars (no default password in code).
- Short-lived JWT (15 min) in **HttpOnly, Secure, SameSite=Strict** cookie.
- CSRF protection: `HttpOnly` antiforgery cookie + `X-CSRF-TOKEN` header.
- Lockout (5 attempts / 15 min), Rate Limiting (configurable), Problem Details, FluentValidation.
- Move validators to `Identity.Core`.

---

## 2. Architecture & Security Fixes

### Identity Settings
- `RequiredLength = 8`.
- `RequireUniqueEmail = true`.
- `Lockout.MaxFailedAccessAttempts = 5`.
- `Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15)`.
- `User.AllowedUserNameCharacters` (defaults or email). `UserName` will be set to `Email`.

### CSRF Protection
- **Antiforgery Cookie**: Stays `HttpOnly`.
- **GET /api/v1/auth/csrf**: Returns the request token in the JSON body.
- **SPA**: Sends token in `X-CSRF-TOKEN` header for all POST/PUT/DELETE.
- **Validation**: Explicitly validate for JSON endpoints using `IAntiforgery.ValidateRequestAsync`.
- **Rotation**: SPA refetches CSRF token after login and logout.

### JWT
- **Lifetime**: 15 minutes.
- **ClockSkew**: <= 30 seconds.
- **Algorithms**: Restrict to `SecurityAlgorithms.HmacSha256`.
- **Validation**: Fail startup if `JWT_SIGNING_KEY` is missing or < 32 bytes (256 bits).
- **Cookies**: `Secure = true` always in production; conditional for local dev.

### Lockout & Login
- Use `SignInManager.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true)`. This ensures lockout is checked and failure counts are incremented correctly.
- Response: 401 with generic "Invalid email or password" for both wrong password and locked account.

### Rate Limiting
- Configurable limits via `appsettings.json` (e.g., `RateLimitOptions:AuthLimit`).
- Partition by IP using `X-Forwarded-For` (trusted via `KnownProxies`).

### Migrations
- Initial migration `InitialIdentity` in `Identity.Infrastructure`.
- Schema: `identity`.
- Application: `dotnet ef database update` in development.
- **Production**: Never auto-migrate. Use generated SQL scripts or dedicated migration jobs.

---

## 3. Data Model (SQL Server)
- Schema: `identity`.
- `ApplicationUser : IdentityUser<Guid>`.
- `ApplicationDbContext : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>`.

---

## 4. Endpoints

| Method | Path | Auth | Purpose |
|---|---|---|---|
| GET | `/api/v1/auth/csrf` | No | Get CSRF token in body. |
| POST | `/api/v1/auth/register` | No | Register Seeker (201 Created). |
| POST | `/api/v1/auth/login` | No | Login, set JWT cookie. |
| POST | `/api/v1/auth/logout` | Yes | Clear cookies (handled in Controller). |
| GET | `/api/v1/auth/me` | Yes | Get current user info. |

---

## 5. Threats & Mitigations
- **IDOR**: Subject ID from JWT claims only.
- **CSRF**: Antiforgery header + `SameSite=Strict`.
- **Brute Force**: Lockout + Rate Limiting.
- **Enumeration**: Generic errors on login. Register leaks existence (Conflict 409).
- **Proxy**: Forwarded headers trusted only from `KnownProxies`.
- **Data Protection**: Keys must be persisted in deployment (e.g., file system or key vault) to avoid invalidating cookies on restart.

---

## 6. Implementation Steps (Part 1)

1. **Identity.Core**:
   - DTOs: `RegisterRequest`, `LoginRequest`, `AuthResponse`, `UserInfo`.
   - `IIdentityService`: `RegisterAsync`, `LoginAsync`, `GetCurrentUserAsync`.
   - Validators: `RegisterRequestValidator`, `LoginRequestValidator`.
2. **Identity.Infrastructure**:
   - `ApplicationUser`.
   - `ApplicationDbContext` with `identity` schema.
   - `IdentityService` using `UserManager` and `SignInManager`.
   - `JwtTokenGenerator`.
   - `IdentitySeeder`.
   - EF Core Migration.
3. **Api**:
   - `AuthController`.
   - Middleware: `ProblemDetails`, `ForwardedHeaders`, `RateLimiting`.
   - `Program.cs` configuration.
4. **Environment**:
   - Update `.env.example`.

---

## 7. Test Cases (Integration)
- Success: Register, Login, Me, Logout.
- Failures: Duplicate Email, Wrong Password, Lockout (5 attempts), Missing CSRF, Rate Limit.
- Role: Ensure Register creates Seeker.
