---
name: feature-handoff
description: Use at the end of a session or when a feature is done to generate a test checklist and update handoff documentation.
---

# Feature Handoff Skill

## Trigger
Use this skill when ending a development session or completing a feature (Phase 1a/1b).

## Instructions

### 1. Generate Manual Test Checklist
Analyze the actual diff and generate a checklist including:
- **Happy Path**: Successful execution of the main feature flow.
- **Validation**: Server-side input validation checks (required fields, formats, ranges).
- **Permissions**: Verify only authorized roles/owners can perform actions.
- **Edge Cases**: Empty states, network failures, boundary values.
- **Expected Results**: Clearly define what success looks like for each test.

### 2. Update `docs/handoff.md`
Create or update `docs/handoff.md` with:
- **Done**: List completed items.
- **Pending**: Items remaining for this feature/phase.
- **Known Issues**: Bugs or temporary workarounds.
- **Key Decisions**: Rationale for architectural or design choices made.
- **Next Step**: The immediate next priority.

### 3. Verification Rule
- **Never mark a test as passed** unless you have actually executed it and verified the output.
- If you cannot run a test (e.g., depends on external UI), mark it as "Pending Manual Verification".