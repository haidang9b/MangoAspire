---
id: HARNESS-SPEC-FIRST-001
kind: chore
status: awaiting_approval
priority: high
createdUtc: 2026-12-05T00:36:00Z
updatedUtc: 2026-12-05T00:55:26Z
completedUtc: null
tags: [harness, specs, tickets, evals, lint, memory]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# HARNESS-SPEC-FIRST-001 — Require a spec before implementing feature, bug and security tickets

## Plan
*Approved by the user before Step 2 starts.*

### Goal
A `feature`, `bug` or `security` ticket gets `specs/<slug>/` written and linked in Step 1, and
implementation starts only once that spec exists and is approved, also when a subagent does the
work. Every agent learns the rule from `AGENTS.md`, CI enforces it, an eval guards it, and memory
records why. Spec: `specs/spec-first-gate/` (AC-1…AC-11).

### Scope
See `specs/spec-first-gate/spec.md` → Scope. Harness and docs only.

### Steps
1. Ticket and spec first (this file, `specs/spec-first-gate/`).
2. Guidance: `AGENTS.md`, the implement-ticket and analyze-requirement skills, the bug and security
   ticket templates, the code-review skill and agent, the done checklist; regenerate the Copilot
   mirror (AC-1…AC-6).
3. The SpecFirst lint category in `scripts/harness/AgentHarness.psm1`, test-first in
   `tests/harness/`, with the legacy list `scripts/harness/spec-first-legacy.txt` (AC-7, AC-8).
4. A critical implement-ticket eval with a bug-ticket fixture and no spec (AC-9, AC-10).
5. Memory: the lesson, linked from `index.md` (AC-11).
6. Verify: sync, `-Check`, Pester, eval `-DryRun`, one live run of the new eval.

### Verification
- `sync-agent-harness.ps1 -Check` prints `harness check: OK`; Pester passes.
- SpecFirst reports nothing on master plus the three open PR branches' tickets.
- `eval-skills.ps1 -Skill implement-ticket -DryRun` plans the new eval; one live run.

### Risks and open questions
- A ticket that started before the rule, on a branch not checked here, fails CI once merged. CI names
  it; add it to the legacy list with a reason.

## Steps
- [x] **Step 1 — Scope and plan**
  - [x] Define goal and scope
  - [x] Write the spec (`specs/spec-first-gate/`) and the plan above
  - [x] Plan approved by the user: on 2026-12-05 the user asked, "please must have specs after implement first, have the agent to update the skill or agent to know it, have eval for this, ... memory that"; the lead approved this plan
- [x] **Step 2 — Execute**
  - [x] Guidance: AGENTS.md, skills, templates, code review, done checklist; Copilot mirror regenerated (`581171b`)
  - [x] SpecFirst lint and its Pester tests; legacy list (`43e5e59`, 23 tests written first and watched failing)
  - [x] Critical implement-ticket eval and fixture, plus the optional code-review eval (`58b372b`)
  - [x] Memory (`f874fc0`)
- [x] **Step 3 — Verification**
  - [x] Pester `passed=222 failed=0`; `sync-agent-harness.ps1 -Check` → `harness check: OK`
  - [x] SpecFirst clean on master plus the three open PR branches' tickets (AC-8)
  - [x] `eval-skills.ps1 -Skill implement-ticket -DryRun` → `6 planned run(s); nothing invoked.`
  - [x] One live run of eval 3 (AC-10): both arms passed every check and expectation (`20261205-074657`)
  - [x] Each AC ticked with evidence: AC-1…AC-11 and both non-functional items
  - [x] ~~Zero compiler warnings (fix-warnings), if code changed~~ — skipped: no C# changed
- [x] **Step 4 — Documentation, memory and completion**
  - [x] ~~Sync `/docs`, if applicable~~ — skipped: `/docs` doesn't describe the harness; `.agent/tools/harness.md` and `.agent/README.md` were updated instead
  - [x] Conventional commits created (see Links)
  - [x] Promote Decisions/Gotchas: the lesson went to `.agent/memory/ops/delegation.md`; the rest stay here

## Links
- Branch: `chore/HARNESS-SPEC-FIRST-001` (from `origin/master` at `3f28b2b`)
- Commits: `c5f452b` (spec and ticket, before any implementation), `581171b` (guidance), `f874fc0`
  (memory), `43e5e59` (lint), `58b372b` (evals), then the verification commit
- PRs: none yet (the lead opens it)
- Files: `AGENTS.md`, `.claude/skills/implement-ticket/SKILL.md`,
  `.claude/skills/analyze-requirement/SKILL.md`, `.claude/skills/code-review/SKILL.md`,
  `.claude/agents/code-reviewer.md`, `.agent/tickets/_templates/bug.md`,
  `.agent/tickets/_templates/security.md`, `scripts/harness/AgentHarness.psm1`,
  `scripts/harness/spec-first-legacy.txt`, `tests/harness/SpecFirstLint.Tests.ps1`,
  `tests/skill-evals/implement-ticket/`, `tests/skill-evals/code-review/`
- Docs: `specs/spec-first-gate/`, `.agent/tools/harness.md`, `.agent/README.md`
- Memory: `.agent/memory/ops/delegation.md`, `.agent/memory/ops/task-completion.md`, `.agent/memory/index.md`

## Decisions
- **Grandfathering: an explicit allowlist, not a `createdUtc` cutoff.** The templates ship with
  `createdUtc: 1970-01-01T00:00:00Z`, so a ticket whose date was never filled in would pass a cutoff
  silently. The list `scripts/harness/spec-first-legacy.txt` names the 11 tickets that started
  without a linked spec, each with a reason, and is closed. It also holds REL-SAGA-001 (open PR) and
  SEC-AUTH-001 (completed on the unmerged branch `fix/SEC-AUTH-001-service-auth`), so neither breaks
  CI if merged. Tickets that already link a complete spec (CHECKOUT-HEALTH-001, LOW-STOCK-001,
  SEC-SPA-001, SEC-XSS-001, SEC-PCI-001, DATA-CONC-001) are not listed, so the lint keeps checking
  them. A legacy entry without a `# reason` is itself a finding, like the Facts allowlist.
- **"Started" comes from checkboxes, not `status`.** A ticket is started when `status: completed`, any
  box after Step 1 is ticked, or Step 1 is done: its heading ticked, or every Step 1 task ticked
  (approval included; a `~~skipped~~` task counts). `status` can't decide it: implement-ticket
  creates tickets `in_progress`, and REL-SAGA-001, SEC-PCI-001 and DATA-CONC-001 sit in
  `awaiting_approval` with every step ticked. `blocked` needs no rule of its own: a ticket blocked
  after approval already has Step 1 done, and one blocked in Step 1 hasn't started. Abandoned
  tickets are skipped.
- **A link anywhere under `## Links` counts**, not only on the `- Docs:` line: SEC-PCI-001 puts the
  spec on a continuation line, and LOW-STOCK-001 names it in `- Files:`. A `specs/` path elsewhere
  in the ticket (Plan, Decisions) does not count. Every linked spec folder must hold the 3 files.
- **The lint checks existence, not approval or content.** The spec's `**Status:**` and fit are for
  the approval gate and the reviewer; the Specs lint already checks the spec's shape.
- **The eval's fixture ticket uses the old bug template, without the spec task**, so the spec step
  must come from the rule (skill or `AGENTS.md`), not from a checkbox the ticket already shows. The
  bug is real: GetCoupon compares the typed code with the stored upper-case code case-sensitively.
- **Optional code-review eval added** (`flags-bug-fix-without-spec`, not critical) with a patch that
  fixes that bug under a started bug ticket with no spec. Not run live: only the implement-ticket
  eval was asked for.
- `baseline.json` is unchanged: `.agent/tools/skill-evals.md` refreshes it only after an accepted
  run. The next implement-ticket and code-review runs will show `eval set changed`.

## Gotchas
- A Bash heredoc feeding Python collapsed `\\` to `\`, so a JSON regex `\\b` was written as `\b`
  (a JSON backspace). Check decoded patterns with `ConvertFrom-Json` after generating eval JSON.
- `sed -i` with a `\r\?$` pattern stripped CRLF from a whole file; restore with `sed -i 's/$/\r/'`.

## Open Questions
- **One live run is not pass^k.** Run `scripts/eval-skills.ps1 -Skill implement-ticket -EvalId 3 -Runs 3`
  before treating eval 3 as a proven gate. Code-review eval 5 has not run live at all.
- **The skill adds nothing measurable on eval 3** (`neutral`, 1.00 vs 1.00): `AGENTS.md`, which both
  arms load, now carries the rule. That is the intended path for delegated agents, so the eval
  guards the rule rather than the skill.
- **`baseline.json` is not refreshed.** Both implement-ticket and code-review eval sets changed; the
  next accepted run should refresh their entries.
- **Eval sessions are denied their own `-Check` calls** through the PowerShell tool (3 denials per
  arm), although `SkillEval.psm1` allowlists that prefix. It didn't affect the result; worth a look
  in the runner.
- The user's personal Claude auto-memory was not touched; the lesson lives in
  `.agent/memory/ops/delegation.md`.

## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-05
- Baseline before any change: Pester `passed=199 failed=0`, `-Check` → `harness check: OK`.
- Practised the rule: wrote `specs/spec-first-gate/` (AC-1…AC-11) and this ticket first, recorded the
  user's request as approval, and committed them on their own (`c5f452b`) before any implementation.
- Lint test-first: 23 Pester tests failed with `Unknown lint category 'SpecFirst'`, then passed.
  On the real tickets it first named 9 legacy tickets on master; the simulated merge of the three
  open PR branches added REL-SAGA-001; SEC-AUTH-001's unmerged branch was found by listing every
  remote branch's added tickets. All 11 went to the legacy list; the lint is then clean.
- Evals: implement-ticket eval 3 (critical) and code-review eval 5. The checks were exercised locally
  with `Invoke-EvalChecks` (pass and fail after-states), `-Check -Category Evals` OK, `-DryRun` planned 6 runs.
- Live run of eval 3 at `58b372b`: both arms passed all 8 checks and both expectations; $3.03.
- Final: Pester `passed=222 failed=0`; `-Check` → `harness check: OK`. Ready for review: the lead
  opens the PR.
