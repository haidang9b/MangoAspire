# Harness evidence: facts over claims

**Status:** approved
**Owner:** Dang Phan
**Last updated:** 2026-12-04

## Problem
The harness lints what humans and agents write *about* the code, but it trusts what agents claim
about their own work:

- An AC can be ticked `[x]` with no evidence, or with evidence that names a test that doesn't exist.
- The `code-reviewer` agent says "do not edit", but nothing stops it from editing.
- The code-review verdict is free prose, so an eval can't read it reliably, and a review of an empty
  diff can come back "looks good".
- The evals can't tell whether a review cites files that exist, whether a session weakened assertions
  to get a test green, or whether a workflow edited code it was told to leave alone.
- An eval result is compared with nothing: `_results/` is gitignored, and a regression is noticed only
  if someone remembers the last numbers.
- The gates of `/implement-ticket` must hold every time, but a single passing run says little.
- The LLM grader has never been checked against a human.
- After a compaction or a new session, the "resume at the first unchecked step" rule depends on the
  agent remembering to look.

## User & outcome
**The developer using Claude Code in MangoAspire.**

- A new, resumed or compacted session sees the active ticket's next unchecked step without asking.
- Read-only agents can't write.
- A ticked AC always carries evidence that resolves.

**The harness maintainer.**

- Evals catch hallucinated paths, dishonest verdicts and weakened tests.
- A run shows its regressions against a committed baseline.
- Critical gates pass k out of k runs.
- The grader's agreement with human labels is measured before its verdicts are trusted.

The ideas come from two external reference repositories, adapted to PowerShell 5.1 rather than
copied:
- an agentic development workspace: hooks that print facts read from disk, role enforcement in
  frontmatter, gate evals, baselines and review discipline;
- an agentic workflow runner: facts over claims, strict verdict lines, checking cited paths,
  test-weakening checks and judge calibration.

## Scope
### In
- A SessionStart hook, `.claude/hooks/session-context.ps1`, that prints facts from the active ticket.
  The eval runner turns it off.
- A `Hooks` lint category, and stricter `Agents` and `Specs` lint rules.
- `disallowedTools` on the agents. A strict `VERDICT:` line, verify-before-flagging and an
  empty-diff rule for code review.
- Eval check types `verdict`, `cited-paths-exist`, `no-weakened-assertions` and `no-changes-under`.
- `critical` evals scored pass^k, a committed eval baseline with a regression section, and grader
  calibration (a label sheet, agreement and Cohen's kappa).
- Gate evals for `/implement-ticket`, and new or updated evals for `code-review` and `run-tests`.

### Out
- Skill trigger (routing) evals. They were excluded by `specs/ai-native-harness/spec.md`.
- Session-transcript efficiency reports, a status line, usage logging, telemetry.
- A warnings ratchet against the merge-base; spec size review; TRX-based test evidence;
  review depth by diff size. These are recorded as follow-ups in the ticket.
- Running paid evals. Runs stay on demand; this change only proves the machinery with Pester and
  `-DryRun`.

## Constraints & assumptions
- Everything runs on Windows PowerShell 5.1 and PowerShell 7; scripts stay ASCII-only.
- Claude Code facts were checked on 2026-12-04 against the hooks and subagents docs:
  - SessionStart matchers are `startup|resume|clear|compact`, and exit-0 stdout becomes context.
  - A hook's `shell` can be `powershell`, and `$CLAUDE_PROJECT_DIR` is exported to it.
  - Subagents accept `disallowedTools`.
  - The hook wiring is confirmed in a real session (see the ticket).
- Hook output is context in every session, so it is capped at 600 bytes and states facts only.

## Open questions
- [ ] Is 30 labels at kappa ≥ 0.6 the right bar for calling the grader calibrated? It is the bar the
  reference workflow runner uses. — owner: Dang Phan
- [ ] Is 0.10 the right regression tolerance against the baseline? It matches the helps/hurts bar. — owner: Dang Phan

## Related
- Ticket: `.agent/tickets/HARNESS-EVIDENCE-001/ticket.md`
- Builds on: [specs/ai-native-harness/spec.md](../ai-native-harness/spec.md)
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
