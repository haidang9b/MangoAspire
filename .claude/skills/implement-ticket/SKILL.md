---
name: implement-ticket
description: Use when the user runs /implement-ticket to carry a ticket from spec and plan through implementation, AC verification and documentation.
disable-model-invocation: true
---

# Implement Ticket

End-to-end execution of a ticket: spec and plan → implementation → AC verification → docs, memory
and commit.

## State contract

- **One file is the state:** `.agent/tickets/<TICKET-ID>/ticket.md`.
  - The front-matter (`kind`, `status`, `priority`, timestamps) is the header.
  - `## Steps` checkboxes are progress.
  - `## Plan`, `## Decisions`, `## Gotchas`, `## Open Questions`, `## Blockers` and `## Session Log` are prose.
- **Create or resume a ticket** for any multi-step task, not only when this skill is invoked.
  - **New:** pick `kind` (`feature | bug | chore | security | refactor | spike`) and copy
    `.agent/tickets/_templates/<kind>.md`. Fill `id` (= directory name), the title, `createdUtc` and
    `updatedUtc`, set `status: in_progress`, and set `activeTicketId` in `.agent/state/current.json`.
  - **Existing:** resume at the first `- [ ]` step, then the first unchecked task inside it, scanning
    top to bottom. `- [x] ~~title~~ — skipped: <reason>` counts as closed.
- **After every state change,** edit `ticket.md` directly: check the box, update `updatedUtc`,
  append to the Session Log if it's worth remembering.
- **Load memory progressively:** `.agent/memory/index.md` first, then only the domain files it
  lists for this area.

## Step 1 — Spec and plan

1. **Bug first:** for a `bug`, run phases 1–4 of the `diagnose-bug` skill. Its repro and proven root
   cause are what the spec and the fix plan are written from.
2. **Spec, mandatory for `feature`, `bug` and `security`:** read and follow
   `.claude/skills/analyze-requirement/SKILL.md`, even when users can't see the change. It writes
   `specs/<slug>/` (spec, acceptance criteria, test plan) from `specs/_template/`. Record
   `specs/<slug>/` under `## Links` → Docs. A ticket from an older template may lack the spec task:
   add it to Step 1. `chore`, `refactor` and `spike` write a spec only if they change user-facing
   behaviour. Every kind drafts `## Plan` from its template sections.
3. **Context search:** the backend `Features/` and `Routes/` slices and the frontend components and
   Context that this touches. Record them under `## Links` → Files.
4. **Clarify:** for every open question, read and follow
   `.claude/skills/analyze-open-questions/SKILL.md`, then present its one-line OQ report.
5. **Pause:** set `status: awaiting_approval` and wait. On approval, check the Step 1 tasks, set
   `status: in_progress`, and set the spec's `**Status:** approved`. If the work won't fit one session,
   offer `/slice-spec`.

## Step 2 — Implementation

Follow `## Steps` → Step 2 and the spec's ACs, or the slices of the spec's `plan.md` in `Blocked by`
order. Check each task's box as you go.

- **Test first:** drive every behaviour change with the `tdd` skill, one AC at a time. A bug fix starts
  from the loop that Step 1 turned red.
- **Guardrails:** `AGENTS.md` → Guardrails holds for every file. Slice, route and event templates are
  in the `add-feature-slice` skill.
- **Open questions:** never build a recommended option in place of a decision. Tag work that needs
  an open OQ `waits on OQ-n`; a new undecided point goes through `analyze-open-questions` first.

## Step 3 — Verification

1. **Backend:** `dotnet test MangoAspire.sln` (or the affected `*.Tests` project). Cover touched logic
   that still has no test with the `create-unit-test` skill.
2. **Frontend:** there is no test runner. Run `pnpm --dir src/UI/mango-ui lint` and `build`.
3. **Warnings:** the change adds no new build warnings. Compare against a baseline build: only CS1998
   and CS4014 fail the build, and about 100 nullable warnings already exist. To clear warnings, follow
   `.claude/skills/fix-warnings/SKILL.md`.
4. **ACs:** for each `AC-n` in `specs/<slug>/acceptance-criteria.md`, tick it `[x]` **only** with
   cited evidence (a test name, or a command plus its output line). List every unmet AC.
5. **On failure** (a failing test or an unmet AC): set `status: blocked`, add
   `### blk-N — <summary> (severity: …, opened: <date>, resolved: open)` under `## Blockers` with
   the repro, and stop for instructions.
6. **Review:** run the `code-review` skill on the whole change, fix every Critical finding, and re-run
   the tests that the fix touches.

## Step 4 — Docs, memory, completion

1. **Docs:** if `/docs` is affected, read and follow `.claude/skills/update-docs/SKILL.md`. `/docs` is
   human documentation; never write memory, ticket state or specs there. Record the files under
   `## Links` → Docs.
2. **Commit:** use the `generate-commit` skill and record the hash under `## Links` → Commits.
3. **Memory:** promote durable, non-obvious `## Decisions` / `## Gotchas` into
   `.agent/memory/domains/`. Add any new domain file to `.agent/memory/index.md` in the same edit,
   and follow `.agent/memory/MEMORY_GUIDE.md`.
4. **Complete:** set the spec's `**Status:** shipped`, the ticket's `status: completed` and
   `completedUtc`, and clear `activeTicketId`. Nothing is moved; `status: completed` is the archive.

## Safety

- **Gatekeeper:** do not start Step 2 until the plan is approved and, for `feature`, `bug` and
  `security` tickets, `specs/<slug>/` exists, is linked under `## Links` and is approved. `-Check`
  (SpecFirst) fails a started ticket without one.
- **Delegating:** a brief that hands a ticket, or part of one, to a subagent names the ticket file
  and this Step 1 spec step, or the approved spec to implement. A subagent follows only the steps
  its brief or `AGENTS.md` names.
- **Skipping is explicit:** strike a task through with `— skipped: <reason>`; never check it silently.
- **Fail fast:** a failing test or an unmet AC stops the workflow with a recorded blocker.
