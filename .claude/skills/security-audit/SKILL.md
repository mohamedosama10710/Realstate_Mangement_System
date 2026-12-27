---
name: security-audit
description: Use before merging a feature or when asked for a security review to audit code for common vulnerabilities.
---

# Security Audit Skill

## Trigger
Use before merging a feature, completing a phase, or when explicitly requested for a security review.

## Audit Checklist
Inspect the codebase for the following:
- **Authentication**: JWT/Cookie security, token rotation, lockout mechanisms.
- **Authorization & IDOR**: Server-side ownership checks on every resource access/update.
- **Input Validation**: `FluentValidation` rules, type checks, and range constraints.
- **Injection**: SQL (EF Core parameterization) and Elasticsearch query construction.
- **File Uploads**: Presigned URL safety, file type/size verification, EXIF stripping.
- **XSS/CSRF**: Secure cookie flags; ASP.NET Core antiforgery validation on every cookie-authenticated state-changing endpoint; CSRF protection on Next.js Server Actions and Route Handlers.
- **Rate Limiting**: Throttling on login, search, and sensitive endpoints.
- **Secrets**: Scan for API keys, connection strings, or credentials in Git/code.
- **Dependencies**: Check for known vulnerable packages with `dotnet list package --vulnerable --include-transitive` (backend) and `npm audit` (frontend).

## Reporting Format
Report findings ranked by severity (Critical, High, Medium, Low):
- **Location**: `file_path:line_number`
- **Finding**: Concise description of the defect.
- **Impact**: Potential consequence (e.g., unauthorized data access).
- **Fix**: Recommended remediation steps.

## Read-Only Constraint
- This is a read-only audit. **Do not modify code** without explicit approval for the proposed fixes.