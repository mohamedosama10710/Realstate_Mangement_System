# Real Estate Map-Search Platform

## Project Summary
Real estate map-search platform for Saudi Arabia (launching in Riyadh), built with **Next.js + TypeScript** (frontend) and **ASP.NET Core .NET 10, EF Core, SQL Server, Elasticsearch** (backend) following a **Modular Monolith with Clean Architecture**.

## Structure & Modules
- **Modules**: `Identity`, `Listings`, `Search`, `Messaging`, `Bookings`, `Admin`.
- **Frontend**: Next.js, Tailwind, ArcGIS Maps SDK (RTL Arabic first).
- **Files**: SeaweedFS (local), Cloudflare R2 / Azure Blob (production).

## Git Rules
- Work **only** on `feat/*` branches.
- **Never** commit, merge, or push to `main`.
- Always check the current branch before making any changes.
- End commit messages with:
  `Co-Authored-By: Claude Code <noreply@anthropic.com>`

## Build, Lint, & Test Commands
- Backend build/test: `dotnet build`, `dotnet test` (TODO: verify test suite setup)
- Frontend build/lint: `npm run build`, `npm run lint` (TODO: verify npm scripts setup)

## Security Basics
- Server-side authorization and ownership checks on every resource (**IDOR prevention**).
- HttpOnly Secure cookies for tokens with CSRF protection (no tokens in `localStorage`).
- Validate all inputs on the server.
- No secrets in code or Git. Audit log all admin actions.

## Working Style
- At the start of each session, read `docs/handoff.md` (if it exists) before planning any work.
- Small, incremental tasks.
- Plan before coding.
- Explain key architectural and design decisions clearly to support the developer's learning process.
