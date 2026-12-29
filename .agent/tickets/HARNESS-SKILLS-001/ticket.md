---
id: HARNESS-SKILLS-001
kind: chore
status: completed
priority: normal
createdUtc: 2026-12-29T11:25:00Z
updatedUtc: 2026-12-29T12:18:36Z
completedUtc: 2026-12-29T12:18:36Z
tags: [harness, skills, evals]
---

# HARNESS-SKILLS-001 — Replace the superpowers plugin with project workflow skills

## Plan
*Approved by the user before Step 2 starts.*

### Goal
Remove the superpowers plugin from this project. Replace it with skills adapted from Matt Pocock's
engineering skills, kept in the repo and fitted to its ticket workflow. They must fully support feature
work, bug fixing and root cause analysis, and be tested.

### Scope
- **In:** the plugin setting; the skills `diagnose-bug`, `tdd`, `/grill-requirement` and `/slice-spec`;
  their routes from `AGENTS.md`, `/implement-ticket` and the ticket templates; Pester contract tests and
  eval sets.
- **Out:** the `code-review` skill (EVAL-REVIEW-001 owns its evals);
  superpowers installs of other projects; upstream skills with no gap to fill here (see Decisions).

### Steps
1. Write `tests/harness/WorkflowSkills.Tests.ps1` and watch it fail.
2. Write the skills, their references and the licence notice.
3. Route to them from `AGENTS.md`, `/implement-ticket` and the bug, feature and security templates.
4. Raise the model-invocable skill budget from 6 to 8, and make the plugin's skill prefix a stale term.
5. Uninstall the plugin at project scope.
6. Write the eval sets and run them.

### Verification
- `Invoke-Pester -Path tests/harness` passes, and `-Check` reports nothing.
- `scripts/eval-skills.ps1` for the four new skills and `implement-ticket`.

### Risks and open questions
- A skill the model doesn't reach for changes nothing. `AGENTS.md` names both model-invocable ones for
  that reason, and the templates put them on the ticket's checklist.

## Steps
- [x] **Step 1 — Scope and plan**
  - [x] Define goal and scope
  - [x] Write the plan above
  - [x] Plan approved by the user: on 2026-12-29 the user asked for the replacement and for tests, and named the scope (features, bugs, RCA)
- [x] **Step 2 — Execute**
  - [x] Contract tests, red first
  - [x] Skills, references and licence notice
  - [x] Routing, templates and lint budget
  - [x] Plugin uninstalled at project scope
  - [x] Eval sets
- [x] **Step 3 — Verification**
  - [x] Pester and `-Check` passing: 294 passed, 0 failed; `harness check: OK`
  - [x] Evals run and read: every critical gate of the four new skills passed 3 of 3 with-skill runs
- [x] **Step 4 — Documentation, memory and completion**
  - [x] Harness docs synced (`.agent/README.md`, `.agent/tools/harness.md`)
  - [x] Conventional commit created

## Links
- Branch: `chore/HARNESS-SKILLS-001-project-skills`
- Commits:
- PRs:
- Files: `.claude/skills/`, `tests/harness/WorkflowSkills.Tests.ps1`, `tests/skill-evals/`
- Docs: `.agent/tools/harness.md`
- Memory:

## Decisions
- **Copied and rewritten, not installed.** Upstream assumes an issue tracker, `GLOSSARY.md`, ADRs and a
  setup command. Here the ticket file, `specs/` and `.agent/memory/` already do those jobs.
- **Budget raised from 6 to 8 instead of hiding a skill.** `/implement-ticket` has to be able to load
  `diagnose-bug` and `tdd`, so they can't be user-only. The plugin took 14 entries out of the listing
  when it left, so sessions still start with less than before.
- **RCA is an exit of `diagnose-bug`, not a skill of its own.** Both need the same proof. Only the ending
  differs.
- **Where each superpowers skill went:**
  - brainstorming → `/grill-requirement`, then `/analyze-requirement`;
  - writing-plans, executing-plans, subagent-driven-development, dispatching-parallel-agents and
    using-git-worktrees → `/slice-spec` and `.agent/memory/ops/delegation.md`;
  - systematic-debugging → `diagnose-bug`; test-driven-development → `tdd`;
  - requesting-code-review and receiving-code-review → `code-review`, now a step of `/implement-ticket`;
  - verification-before-completion → the evidence rule in `AGENTS.md` and the task-completion checklist;
  - finishing-a-development-branch → Step 4 of `/implement-ticket` and the pull request template;
  - using-superpowers → the Skills line in `AGENTS.md`;
  - writing-skills and diagnosing-superpowers → dropped (`.agent/tools/skill-evals.md` covers testing a
    skill).
- **Upstream skills not adapted:** `code-review` and `implement` (already here); `triage`, `wayfinder` and
  `setup-matt-pocock-skills` (need an issue tracker); `ask-matt` (a router for skills we don't have);
  `pr` (the pull request template does it); `domain-modeling` (its questions went into
  `/grill-requirement`; memory is the glossary); `prototype`, `research`, `codebase-design`,
  `improve-codebase-architecture`, `retro` and `wizard` (no gap yet).

## Gotchas
- Never let a diagnosis probe by editing `src/` in the user's checkout. The first RCA eval did that, its
  undo failed, and a "don't fix it" request ended with changed product code. Phase 4 now proves the cause
  from the test side or in a throwaway worktree.
- An eval fixture patch is readable through `git log -S`, so a session can find the answer there. The
  `diagnose-bug` setups replace the history with one import commit. Older eval sets still have the leak.
- `implement-ticket` evals 1 and 2 are out of date: they assume that coupon expiry isn't built, but
  BUG-COUPON-001 shipped it. One expectation in each fails with and without the skill. Every
  deterministic check passes with it.
- `-Check` fails in a checkout that has worktrees under `.claude/worktrees/`: it scans them too, and
  dies on paths that are too long. Run it in a clean worktree.

## Open Questions
## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-29
- With the eval's seeded cart bug in place, all 99 ShoppingCart tests on `1442e78` pass: no test seeds two shoppers'
  carts with the same product. The product code is correct; the gap is in the tests.
- Evals (`claude-sonnet-5-6`), pass rate with / without the skill: grill-requirement 1.00 / 0.57,
  slice-spec 1.00 / 0.66, diagnose-bug 1.00 / 0.91, tdd 1.00 / 1.00. The `tdd` evals don't show a gain:
  the model already works test-first on tasks this small, so it needs harder ones.
- Fixed from eval findings: probes in `src/`, rival hypotheses skipped when the first one fits, and
  undecided rules built into a slice.
