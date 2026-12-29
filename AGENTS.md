# AGENTS.md

MangoAspire: .NET 11 + Aspire microservices (Vertical Slice), a React/Vite SPA in `src/UI/mango-ui`,
PostgreSQL, RabbitMQ, outbox-based data sync. The dev machine runs Windows + PowerShell; scripts are in `scripts/`.

## Commands

- Restore / build: `dotnet restore MangoAspire.sln` · `dotnet build MangoAspire.sln`
- Run: `dotnet run --project src/Mango.AppHost/Mango.AppHost.csproj`
- Test: `dotnet test MangoAspire.sln`. For one project, pass its `.csproj`; for one test, add
  `--filter "FullyQualifiedName~Class.Method"`.
- Format: `dotnet format --verify-no-changes MangoAspire.sln`
- Warnings: only CS1998 and CS4014 fail the build. About 100 nullable warnings already exist, so add
  no new ones; don't aim for zero
- SPA, from the repo root: `pnpm install --dir src/UI/mango-ui` · `pnpm --dir src/UI/mango-ui dev|build|lint`.
  There is no frontend test runner, so verify with lint + build and never invent test commands.
- E2E (Playwright, needs the AppHost running): `pnpm --dir tests/e2e test`; see `tests/e2e/README.md`.

## Guardrails

- Vertical Slice Architecture by feature (`Features/` + `Routes/`). No Clean/Onion/N-tier layers.
- No repository layer: `DbContext` directly in handlers. Only `Mango.Orchestrators` keeps one, for its saga.
- No cross-slice calls; share infrastructure only.
- Thin `Program.cs`: `AddApiDefaults()` / `AddIntegrationEvents()` (services that consume events) /
  `UseApiPipeline()` / `MigrateDatabaseAsync()`.
- Handlers return `ResultModel<T>`. Business errors throw `DataVerificationException`, which
  `GlobalExceptionHandler` turns into ProblemDetails.
- Every command has a FluentValidation validator. The in-house mediator (`src/Shared/Mediator`)
  runs behaviours in this order: Logging → Validation → Tx.
- Package versions only in `Directory.Packages.props`. pnpm, never npm, for the SPA.
- TypeScript is strict; no `any`.
- Tests use xUnit + Moq + Shouldly, named `Method_When_Condition_Then_Result`.
- Keep changes minimal: don't touch unrelated files or introduce new patterns unasked.

## Where guidance lives

- **Rules** load automatically by file path from `.claude/rules/`; Copilot reads the generated
  mirror in `.github/instructions/` and `.github/agents/`. Never hand-edit it: regenerate with
  `scripts/sync-agent-harness.ps1`, and lint with its `-Check` switch.
- **Skills** live in `.claude/skills/`. Load `diagnose-bug` before fixing a bug or writing an RCA, and
  `tdd` before changing behaviour. Human-run workflows: `/grill-requirement`,
  `/analyze-requirement`, `/slice-spec`, `/implement-ticket`, `/onboarding`, `/update-docs` and
  `/fix-warnings`.
- **Memory** (what is true, and lessons learned): start at `.agent/memory/index.md`, then read only the
  domain files you need.
- **Done checklist:** `.agent/memory/ops/task-completion.md`.

## Specs and tickets

- **Spec first.** A `feature`, `bug` or `security` ticket writes `specs/<slug>/` in Step 1
  (`spec.md`, `acceptance-criteria.md`, `test-plan.md` from `specs/_template/`, plus
  `open-questions.md` while it has open questions, per
  `.claude/skills/analyze-requirement/SKILL.md`) and links it under `## Links` → Docs. Implementation
  starts only once that spec exists and is approved, even if users can't see the change, and also
  when a subagent does the work: a brief that delegates the ticket names this step. `chore`,
  `refactor` and `spike` need a spec only if they change user-facing behaviour. `-Check`
  (SpecFirst) fails a started ticket that links no complete spec.
- Tick an AC only with cited evidence.
- Track any multi-step task in `.agent/tickets/<TICKET-ID>/ticket.md`, a single file:
  - Front-matter holds `kind` / `status`; `## Steps` checkboxes are progress; the rest is prose.
  - `kind` (`feature | bug | chore | security | refactor | spike`) picks the template in
    `.agent/tickets/_templates/`.
  - Resume at the first unchecked step, then its first unchecked task.
  - A skipped task is written `- [x] ~~title~~ — skipped: <reason>`.
