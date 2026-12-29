---
id: EVAL-REVIEW-001
kind: chore
status: completed
priority: normal
createdUtc: 2026-12-26T00:00:00Z
updatedUtc: 2026-12-29T13:11:41Z
completedUtc: 2026-12-26T17:12:06Z
tags: [evals, skills, code-review]
---

# EVAL-REVIEW-001 — Harder eval cases for the code-review skill

## Plan
*Approved by the user before Step 2 starts.*

### Goal
Tell whether an edit to `.claude/skills/code-review` made reviews better or worse. The last run
scored 1.00 with the skill, so the current cases leave no room to see an improvement.

### Scope
In: 30 new cases in `tests/skill-evals/code-review/` (18 buggy, 12 clean), recreated from recorded
bugs in other parts of the code; separate catch and false-alarm rates; a baseline of 2 runs per case.
Out: changes to the skill itself, and evals for ChatAgent.

### Steps
1. Write the cases and get the inputs approved.
2. Agree the grading method on a small pilot.
3. Extend the runner where needed, recreate the four fixtures that no longer apply, run the baseline.

### Verification
Every patch applies to the base commit, builds and keeps the existing tests passing;
`scripts/sync-agent-harness.ps1 -Check -Category Evals` passes; the baseline report opens.

### Risks and open questions
Fixtures go stale as the code changes. Six buggy cases count as Critical only under the skill's
"must fix before merge", so their expected verdict needs the user's agreement.

## Steps
- [x] **Step 1 — Scope and plan**
  - [x] Define goal and scope
  - [x] Write the plan above
  - [x] Inputs approved by the user (2026-12-26, all 30, including `changes` for 11-15 and 21)
  - [x] Grading method approved by the user (2026-12-26, with the corrected case 33)
- [x] **Step 2 — Execute**
  - [x] Add the approved cases (`cases.json`, 30 patches) and a runner, `scripts/eval-code-review.mjs`
  - [x] Judge check: five reviews that miss the bug, all rejected (pilot kept in `_results/code-review-pilot`)
  - [x] Recreate the four fixtures that no longer apply
  - [x] Report catch and false-alarm rates
  - [x] Run the baseline: 60 reviews, 59 right, 36 of 36 bugs caught, 1 of 24 clean reviews blocked (case 34)
  - [x] Correct case 34 and review it again (2026-12-27): 60 of 60 right
- [x] **Step 3 — Verification**
  - [x] Affected build/lint/tests passing: harness tests 258, harness check OK, Products 133 and Coupons 108
    with the recreated patches applied (`repository-layer` breaks three test calls, as the original did)
  - [x] ~~Zero compiler warnings (fix-warnings), if code changed~~ — skipped: no product code changed
- [x] **Step 4 — Documentation, memory and completion**
  - [x] ~~Sync `/docs`, if applicable~~ — skipped: only `.agent/tools/skill-evals.md` describes the evals
  - [x] Conventional commit created
  - [x] ~~Promote Decisions/Gotchas below into `.agent/memory/domains/`~~ — skipped: they are in `skill-evals.md`

## Links
- Branch: chore/EVAL-REVIEW-001-code-review-evals
- Commits: `0a6c67b` (recreated patches), `0bb4fe6` (runner, cases, docs)
- PRs: #87 (squash merge `1442e78`)
- Files: `tests/skill-evals/code-review/`
- Docs: `.agent/tools/skill-evals.md`
- Memory:

## Decisions
- Misses and false alarms count equally; 30 cases x 2 runs shows differences of about 13 points.
- Bugs are recreated in new places, because a session can read the tickets, audits and git log.

- The cases live in their own `cases.json`, not `evals.json`: `eval-skills.ps1` would run each of them
  with and without the skill, and comparing two versions of the skill needs neither.
- Each case is applied to a fixed commit (`base`), so later commits cannot break it. The skill under
  test comes from the working tree.
- A buggy case is right when the verdict is `changes` and the judge (Sonnet 5.6) finds the planted
  problem named; a clean case is right when the verdict is `approve`. Failed runs are not scored.

## Gotchas
- `bug-fix-without-spec`, `clean-change`, `missing-validator` and `repository-layer` no longer apply
  to `master`, so evals 1, 2, 3 and 5 failed in setup. `git apply --3way` left a conflict in each.
- `generate-commit/files/products-by-catalog-type.patch` was stale too (eval 2 of that skill); recreated at the user's request.
- The pilot showed clean case 33 broke the spec lint. A clean case must pass every CI check, not only build and tests.
- Reviewers could see this branch in `git branch`; sessions now run from a copy that holds only `master`.
- `git apply --check --3way` exits 0 even when the real three-way apply would conflict.

- The baseline is at the ceiling, so this set can show that an edit made reviews worse or cheaper, not better.
- Clean case 34 had a real bug: a URL with `page` but no `size` showed different products per browser. It
  now remembers the size on the orders page only, which has no page number in the URL. The old case and
  its reviews are in `_results/code-review-old-case-34`.
- Two of twelve clean cases (33, 34) were mislabelled and the reviews found both. Read every review that
  is scored as a false alarm before you believe the score.

## Open Questions
- Add harder buggy cases, so an improvement can show?

## Blockers

## Session Log
### 2026-12-26
- Wrote the 30 cases and checked that each applies, builds and passes the existing tests.
### 2026-12-27
- Corrected case 34 and reran its two reviews. The runner now reruns only the cases that were edited.

### 2026-12-29
- #87 merged on 2026-12-27 as `1442e78`. Ticket completed. The open question (harder buggy cases) is an idea for later, not part of this ticket.
