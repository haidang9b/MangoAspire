---
id: HARNESS-EVIDENCE-001
kind: chore
status: in_progress
priority: normal
createdUtc: 2026-12-04T12:19:29Z
updatedUtc: 2026-12-04T17:00:00Z
completedUtc: null
tags: [harness, hooks, agents, evals, specs]
---

# HARNESS-EVIDENCE-001 — Harness evidence: facts over claims

## Plan
*Approved by the user before Step 2 starts.*

### Goal
Adopt the parts of two external reference repositories, an agentic development workspace and an
agentic workflow runner, that make the harness check evidence instead of trusting claims. Spec:
`specs/harness-evidence/` (AC-1…AC-9).

### Scope
See `specs/harness-evidence/spec.md` → Scope.

### Steps
TDD throughout: write the Pester test, watch it fail, then implement.
1. Eval check types `verdict`, `cited-paths-exist`, `no-weakened-assertions` and `no-changes-under`
   in `scripts/harness/SkillEval.psm1` (AC-5).
2. pass^k for critical evals, the baseline section and grader calibration in `SkillEval.psm1`
   (AC-7, AC-8, AC-9).
3. The SessionStart hook `.claude/hooks/session-context.ps1`, and the runner's off switch (AC-1).
4. The `Hooks` lint, the agent tool-access lint and the AC evidence lint in
   `scripts/harness/AgentHarness.psm1` (AC-2, AC-3, AC-6).
5. Content:
   - wire the hook in `.claude/settings.json`;
   - agent frontmatter;
   - the code-review skill, agent and rules (AC-4);
   - eval sets for code-review, run-tests and implement-ticket;
   - `baseline.json`;
   - docs in `.agent/tools/`.
6. Verify: Pester, `-Check`, eval `-DryRun`, and one real session for the hook.

### Verification
- Pester passes and `-Check` exits 0.
- `eval-skills.ps1 -DryRun` lists the new evals.
- One `claude -p` session shows the hook's context.
- Each AC is ticked with evidence.

### Risks and open questions
See `specs/harness-evidence/spec.md` → Open questions and `test-plan.md` → Risks.

## Steps
- [x] **Step 1 — Scope and plan**
  - [x] Define goal and scope (two read-only surveys of the reference repos, claims spot-checked)
  - [x] Write the spec (`specs/harness-evidence/`) and the plan above
  - [x] Plan approved by the user: on 2026-12-04 the user asked to apply what is good and to add tests
- [x] **Step 2 — Execute**
  - [x] Task 1: Eval check types (Pester `SkillEvalChecks.Tests.ps1`, 24 tests)
  - [x] Task 2: pass^k, baseline, grader calibration, eval-set hash (Pester `SkillEvalScoring.Tests.ps1`, 23 tests)
  - [x] Task 3: SessionStart hook (Pester `SessionContext.Tests.ps1`, 12 tests)
  - [x] Task 4: Hooks, Agents and AC-evidence lint (Pester `HarnessEvidenceLint.Tests.ps1`, 22 tests)
  - [x] Task 5: Content, wiring and docs
  - [x] Task 6: Fix the independent review's findings, test-first (Pester 173 → 199)
- [ ] **Step 3 — Verification**
  - [x] Pester 199/199; `sync-agent-harness.ps1 -Check` → `harness check: OK`
  - [ ] PowerShell 7 / Linux: the CI `harness` job has not run (branch not pushed)
  - [x] `eval-skills.ps1 -Skill code-review,run-tests,implement-ticket -DryRun` → `20 planned run(s); nothing invoked.`
  - [x] Hook confirmed in a real session (startup observed; off switch observed)
  - [ ] Each AC ticked with evidence: AC-1–3 and AC-5–9 and all non-functional are done; AC-4 needs a paid code-review eval run on the committed change
- [ ] **Step 4 — Documentation, memory and completion**
  - [x] Docs in `.agent/tools/harness.md`, `.agent/tools/skill-evals.md` and `.agent/memory/ops/task-completion.md`
  - [x] Conventional commits: one per part (eval engine, hook, lint, skills, spec and ticket), then the absolute-path cleanup
  - [x] Promote Decisions/Gotchas: the hook-shell and alias gotchas went to `.agent/tools/harness.md`; the rest are below

## Links
- Branch: chore/HARNESS-NATIVE-001-ai-native-harness (committed there at the user's request)
- Commits: 4b88837..HEAD on the branch (`git log 4b88837^..`)
- PRs:
- Files: .claude/settings.json, .claude/hooks/, .claude/agents/, .claude/skills/code-review/, .claude/skills/run-tests/, scripts/harness/, tests/harness/, tests/skill-evals/
- Docs: specs/harness-evidence/, .agent/tools/harness.md, .agent/tools/skill-evals.md
- Memory: .agent/memory/ops/task-completion.md

## Decisions
- Read-only agents use `disallowedTools` rather than a `tools` allowlist. The allowlist would also drop
  inherited tools (PowerShell, Serena MCP), and the docs don't confirm that `PowerShell` can be
  listed.
- The hook prints only facts read from disk, with no instructions. Claude Code already injects the
  git status, so the hook doesn't repeat the branch or the dirty count. It prints nothing when there's
  nothing to resume.
- Not adopted, and why:
  - Routing evals: out of scope per `specs/ai-native-harness/spec.md`.
  - The reference's command chain and `planning/` folders: the ticket plus the spec already hold that
    state.
  - Phase cards and resume capsules: those exist for 100–250 KB skills.
  - Telemetry and per-prompt banners: they cost context or send data out.
  - LLM verifiers on every step: a human gates every step here.

## Gotchas
- `"shell": "powershell"` in a hook runs **pwsh**, which this machine lacks. The hook runs through the
  default Git Bash instead, as `powershell -File "$CLAUDE_PROJECT_DIR/..."`.
- `git rev-parse --abbrev-ref HEAD` fails on an unborn branch (a fresh `git init`). Use
  `git symbolic-ref --short -q HEAD`, which also prints nothing for a detached HEAD (eval worktrees).
- A Pester helper named `AC` called `Add-Content`: aliases beat functions. Use Verb-Noun names.
- Running `sync-agent-harness.ps1` rewrites mirror files with LF. A file that was checked out as CRLF
  then shows as modified, with no content diff. Restore it with `git checkout --`; Drift ignores line
  endings.
- A baseline compares like with like only if the eval set is the same, so each run records the git
  blob id of the `evals.json` it used. Changing an eval set shows `eval set changed`, not a regression.

## Open Questions
- **AGENTS.md is not quite true.** It says only `Mango.Orchestrators` keeps a repository, but
  `git grep` also finds `ChatHistoryRepository` (ChatAgent.App) and `ProcessedMessageRepository`
  (`src/Shared/Mango.Infrastructure`). `code-review/references/rules.md` now lists all three as
  existing. Should AGENTS.md name them as exceptions?
- **AC-4 needs a paid run.** It needs `scripts/eval-skills.ps1 -Skill code-review -Runs 3` on the
  committed change. Then refresh `baseline.json` for code-review and run-tests, whose eval sets
  changed.

- **Read-only agents can still write through the shell or Serena.** `disallowedTools` withholds Edit,
  Write and NotebookEdit. PowerShell, Bash and Serena's editing tools stay available, and
  `.serena/project.yml` has `read_only: false`. Full enforcement needs one of:
  - a `tools:` allowlist, once listing `PowerShell` there is confirmed;
  - denying Serena's editing tools by name, once its server runs again and the names can be checked.
- **The Specs lint can't judge relevance.** Any backticked token counts as "citing something", so
  `` `ok` `` passes. Only tests cited after `Pester:`, and `X_When_Y_Then_Z` names, are checked for
  existence.

Follow-ups from the survey, not in this ticket:
- Warnings ratchet: compare build warnings against the merge-base, keyed on code and file. This
  replaces the manual "add no new nullable warnings" rule.
- Spec size review: mark a spec Large on any of these signals, and give Large specs a task-list path:
  - more than one service;
  - a schema change;
  - a contract change;
  - messaging;
  - auth;
  - more than 10 ACs.
- Session-transcript report: count repeated reads, repo-wide greps and re-run tests, and give cost by
  model.
- `run-tests` evidence from TRX files instead of the model's own summary.
- Review depth from the size of the product diff, with a list of sensitive paths.
- Trigger evals, if the superpowers skills start to win routes from project skills.

## Blockers

## Session Log

### 2026-12-04
- Surveyed both reference repositories with two read-only agents, and spot-checked the claims that
  drive this plan in their source:
  - strict parsing of the verdict line;
  - the "this file is new" hint used when checking cited paths;
  - the kappa ≥ 0.6 calibration bar;
  - a SessionStart hook that was never wired;
  - tool restrictions in agent frontmatter.
- Baseline before any change: Pester 92/92, `-Check` OK.
- Built test-first. Each new test was watched failing for the expected reason, then passing:
  - Pester went from 92 to 173.
  - Before the frontmatter changes, `-Check` on this repo found 6 issues (5 Agents, 1 Hooks), all of
    them expected.
  - The new evidence lint found no problems in the earlier spec: every Pester test it cites exists.
  - A mutation probe (renaming one cited test) produced exactly one Specs finding.
- Live checks:
  - `claude -p` on Haiku quoted `SessionStart:startup hook success: Ticket HARNESS-NATIVE-001 …`
    ($0.0034).
  - With `MANGO_SESSION_CONTEXT=off` it answered `NONE` ($0.0020).
- `baseline.json` and `_calibration/labels.json` were generated from the measured run
  `20261116-185611`. The labels file holds 98 grader verdicts, waiting for human labels.
- An independent review by the read-only `code-reviewer` agent returned `VERDICT: changes`, with 19
  findings. I checked each claim before acting and fixed them test-first (Pester 173 → 199):
  - **Critical, CI.** The hook tests ran `powershell`, which Linux CI (`pwsh` on `ubuntu-latest`)
    doesn't have. They now start the PowerShell that runs them.
  - **Checks with false passes:**
    - generic assertions (`Assert.ThrowsAsync<T>(`, present in the run-tests eval's own project);
    - renames that hid changes (`--no-renames`, and old paths are matched);
    - "does not exist" lines that skipped path checks;
    - a backticked verdict line that was rejected;
    - case-only assertion changes;
    - removed `[Fact]` attributes, `Assert.Skip` and Moq `Times.*`;
    - an `int` overflow on line numbers;
    - host names counted as paths.
  - **Scoring:**
    - pass^k now counts run folders and failed expectations, not the rounded `pass_rate`;
    - the eval-set hash is now the file the runner read, and a hash on one side only shows
      `eval set unknown`;
    - the baseline comparison accepts an empty run.
  - **Calibration:**
    - the label sheet is blind, with the grader's verdicts in a separate file;
    - a null `grader_sha` is never counted;
    - a label must be a boolean.
  - **Lint:**
    - Pester titles come from the PowerShell parser, so fixture strings and placeholder wildcards no
      longer count;
    - an Evidence line after a blank line is read;
    - NotebookEdit counts as a write tool.
  - **Hook:** a `null` in `current.json` no longer hides the branch ticket, and `Limit-Text` no
    longer splits emoji.
  - **Guidance:** the `- Evidence:` format is now in `.claude/rules/specs.md` and the spec template.
  - **Evals:** implement-ticket eval 2 now checks directly that AC-1 got ticked.
  - **Partly addressed:** #8 (shell and MCP writes) and #18b (any backtick counts). See Open
    Questions.
  - The new evidence lint then caught this spec citing two Pester tests renamed during the fixes.
