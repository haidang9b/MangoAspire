---
id: HARNESS-OQ-001
kind: chore
status: completed
priority: normal
createdUtc: 2026-12-05T00:00:00Z
updatedUtc: 2026-12-05T21:00:00Z
completedUtc: 2026-12-05T21:00:00Z
tags: [harness, skills, specs, open-questions]
---

# HARNESS-OQ-001 — PO open-question analysis skill and template

## Plan

### Goal
Every open question (OQ) in the spec/ticket flow gets a structured PO analysis instead of a bare
question: problem, context, impact, options, an evaluation matrix when options compete, a PO
recommendation, and an explicit stakeholder decision. The analysis is stored beside the spec.

### Scope
- In: a model-invocable `analyze-open-questions` skill; `specs/_template/open-questions.md`;
  OQ ids in `specs/_template/spec.md`; hooking the skill into `analyze-requirement` and
  `implement-ticket`; a Specs lint that every `OQ-n` has an `## OQ-n` block; the specs rule,
  AGENTS.md and an eval set.
- Out: changes to existing specs (their open questions have no `OQ-n` ids, so the new lint skips them).

### Steps
1. Baseline: run OQ scenarios without the skill and record the failures (writing-skills RED).
2. Write the skill and template against those failures (GREEN), then re-run the scenarios.
3. Hook the skill into the flow; regenerate the Copilot mirror.

### Verification
- The same scenarios with the skill produce `specs/<slug>/open-questions.md` in the template shape.
- `scripts/sync-agent-harness.ps1 -Check -Category Skills,Specs,Rules,Links,Evals,Budget` reports OK.

### Risks and open questions
- Skill listing may not hot-reload for subagents; the flow references the skill by path as well.

## Steps
- [x] **Step 1 — Scope and plan**
  - [x] Define goal and scope
  - [x] Write the plan above
  - [x] ~~Plan approved by the user~~ — skipped: the user gave the full skill spec and the storage location (`specs/<slug>/`) in the request
- [x] **Step 2 — Execute**
  - [x] Baseline scenarios run without the skill; failures recorded
  - [x] Skill and template written; scenarios re-run with the skill
  - [x] Skill hooked into analyze-requirement and implement-ticket; Copilot mirror regenerated
- [x] **Step 3 — Verification**
  - [x] Affected build/lint/tests passing: Pester 203/203; harness `-Check` OK for Budget, Rules,
    Skills, Drift, Specs, Evals, Hooks; Links and Staleness 0 findings on a copy without `.claude/worktrees/`
  - [x] ~~Zero compiler warnings (fix-warnings), if code changed~~ — skipped: no code changed
- [x] **Step 4 — Documentation, memory and completion**
  - [x] ~~Sync `/docs`, if applicable~~ — skipped: no doc describes the spec folder layout
  - [x] Conventional commit created
  - [x] Promote Decisions/Gotchas below into `.agent/memory/domains/`, if non-obvious — the PS 5.1
    ANSI gotcha went to `.agent/memory/ops/commands.md`; the worktrees crash is local, not durable

## Links
- Branch: `chore/harness-oq-001` (based on `origin/master`)
- Commits:
- PRs:
- Files: `.claude/skills/analyze-open-questions/SKILL.md`, `specs/_template/open-questions.md`,
  `specs/_template/spec.md`, `.claude/skills/analyze-requirement/SKILL.md`,
  `.claude/skills/implement-ticket/SKILL.md`, `.claude/rules/specs.md`, `AGENTS.md`,
  `scripts/harness/AgentHarness.psm1`, `tests/harness/AgentHarness.Tests.ps1`,
  `tests/skill-evals/analyze-open-questions/`
- Docs:
- Memory: `.agent/memory/ops/commands.md`

## Decisions
- The analysis lives in `specs/<slug>/open-questions.md`, one `OQ-n` block per question; `spec.md`
  keeps the one-line `OQ-n` entry. Work without a spec keeps the blocks under the ticket's
  `## Open Questions`.

## Gotchas
- `sync-agent-harness.ps1 -Check` with no category crashes on a stale untracked `.claude/worktrees/`
  folder (broken `node_modules` links); run it per category.

## Open Questions
## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-05
- Started from a `/superpowers:writing-skills` request. The user asked that OQ analyses be stored
  in `specs/<slug>/` from a template.
- Baseline (no skill), 4 scenarios: in-flow OQs listed bare with no recommendation or decider;
  multi-option OQ with no criteria matrix and Jira-unfriendly length; simple factual OQ answered
  but new rules decided and the OQ ticked by the agent; under "just make the call" pressure the
  agent wrote "Decided by: Claude ... acting as PO" and invented product rules and ACs.
- Every run named its file differently, which is what the template fixes.
- Pester: 203 passed after adding 4 Specs-lint cases (3 failed first, as expected).
- GREEN (skill present), same 4 prompts: in-flow `/analyze-requirement` invoked the skill on its own
  and wrote `open-questions.md` (7 OQs, Specs lint 0 findings); all blocks Status `open`; deciders
  named (Security lead, Finance, Marketing lead, Legal); extra undecided points became new `OQ-n`.
- REFACTOR (user asked to tighten `answered` blocks): added a per-section recipe. Micro-test on a
  fixed prompt, OQ-1 words: new ~240/170/160/190/180 vs old wording ~560/470/520.
- `tests/skill-evals/analyze-open-questions/` is ready but not run: the eval runner works on the
  committed ref.
- Review round (user asked for a Senior-PO review of the skill). New baselines on the old skill:
  outcome contradicted its own table (flip-gaps labelled `needs-decision`, 4/4 multi-option runs);
  pending decisions listed as gaps; ratings guessed from missing data; no cost of delay; decided
  ACs not traced to their OQ. Decision recording and `/implement-ticket` approval pressure passed.
- Changes: first-match outcome table with gap => `unresolved`; `Depends on` header field; dynamic
  matrix criteria, `Unknown` ratings, `Trade-off` line; Downstream and Cost of delay; decision record
  with who/date/where and `Traced to`; Specs lint for tick <-> decided <-> trace; implement-ticket
  codifies `waits on OQ-n`; eval 4 (records-a-decision).
- Validation: same fixed-facts prompt, 3/3 new runs `unresolved` with `Depends on`, `Unknown`
  ratings and a trade-off line (controls 0/2); decision run traced AC-3..AC-8 to OQ-1, lint clean.
  The `/implement-ticket` run was not repeated after the one-line change.
