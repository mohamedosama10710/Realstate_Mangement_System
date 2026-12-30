# Real Estate Map-Search Platform

## Project
Real estate map-search platform for Saudi Arabia (Riyadh launch, multi-city design).
Next.js + TypeScript, ASP.NET Core (.NET 11), EF Core, SQL Server, Elasticsearch.
Requirements: `docs/PRD.md`. State and next task: `docs/handoff.md`.
Build only the current step in the PRD.

## Architecture
- Modular Monolith, one API host (`src/Api`).
- Modules: `Identity`, `Listings`, `Search`, `Admin`, each `*.Core` + `*.Infrastructure`.
- `*.Core` never references ASP.NET Core, EF Core, or Elasticsearch.
- A module never references another module's Infrastructure.
- Only `src/Api` composes modules. SQL Server is the source of truth.
- Frontend in `frontend/`, Arabic RTL first.

## Git
- Work only on `feat/*` branches. Never commit, merge, or push to `main`.
- Check the current branch before any change. Don't push unless asked.
- End commit messages with:
  `Co-Authored-By: Claude Code <noreply@anthropic.com>`

## Commands
- Services: `docker compose up -d`
- Backend: `dotnet build RealEstatePlatform.slnx`
  and `dotnet test RealEstatePlatform.slnx`
- Frontend (in `frontend/`): `npm run lint` and `npm run build`

## Security
- Server-side authorization and ownership checks on every resource (IDOR).
- Tokens only in HttpOnly Secure cookies, with CSRF protection.
- Validate all input on the server.
- Never commit secrets or print them. New settings go in `.env.example`.
- Audit log all admin actions.
- Never hardcode connection strings or passwords, including in temporary or
  debug files. Delete scratch files before finishing.

## Working Style
- Read `docs/handoff.md` before planning.
- Plan first and wait for approval. Small tasks; stop after each part.
- Add tests with every feature. Never report a check as passed unless you ran it.
- Explain key decisions: the developer is learning this stack.
- At session end, use the `feature-handoff` skill.
- Before merging a feature, use the `security-audit` skill.