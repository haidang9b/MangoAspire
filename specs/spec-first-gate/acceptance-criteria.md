# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks.

- [ ] AC-1: Given `AGENTS.md`, which every agent and delegated subagent loads, when it is read, then "Specs and tickets" states that a `feature`, `bug` or `security` ticket gets `specs/<slug>/` written and linked under `## Links` in Step 1, that implementation starts only once that spec exists and is approved, whether or not users can see the change and also when a subagent does the work, and that `chore`, `refactor` and `spike` tickets need a spec only if they change user-facing behaviour.
- [ ] AC-2: Given `.claude/skills/implement-ticket/SKILL.md`, when Step 1 runs for a `feature`, `bug` or `security` ticket, then it writes the spec through the analyze-requirement skill and links it before pausing for approval. Safety forbids Step 2 until the spec exists and is approved, and requires a brief that delegates a ticket to a subagent to name the spec step.
- [ ] AC-3: Given `.claude/skills/analyze-requirement/SKILL.md`, when the input is a bug report or a security finding instead of a feature request, then the skill applies to it and says how its spec reads (the failure or the threat as the problem, the fixed behaviour as ACs).
- [ ] AC-4: Given `.agent/tickets/_templates/bug.md` and `security.md`, when a ticket is created from them, then its Plan has a `Spec:` line and its Step 1 has the task `Write specs/<slug>/ (analyze-requirement)`, as `feature.md` has.
- [ ] AC-5: Given the code-review skill and the `code-reviewer` agent, when a reviewed change belongs to a `feature`, `bug` or `security` ticket, then a missing `specs/<slug>/` link, or an AC ticked without evidence, is reported as a Critical finding.
- [ ] AC-6: Given `.agent/memory/ops/task-completion.md`, when an agent checks whether it is done, then the checklist includes the spec check for `feature`, `bug` and `security` tickets.
- [ ] AC-7: Given a ticket of kind `feature`, `bug` or `security` that has started implementation (any checkbox after Step 1 ticked, every Step 1 checkbox ticked, or `status: completed`), when `-Check` runs, then the SpecFirst category reports it unless its `## Links` names `specs/<slug>/` and that folder has `spec.md`, `acceptance-criteria.md` and `test-plan.md`. Tickets that have not started, other kinds, abandoned tickets and tickets listed in `scripts/harness/spec-first-legacy.txt` are not reported. A legacy entry without a `# reason` is reported.
- [ ] AC-8: Given every ticket on `origin/master` and the tickets of the open PR branches `fix/REL-SAGA-001-idempotent-saga`, `fix/SEC-PCI-001-stop-storing-card-data` and `fix/DATA-CONC-001-stock-concurrency` merged on top, when the SpecFirst category runs, then it reports nothing.
- [ ] AC-9: Given `tests/skill-evals/implement-ticket/evals.json`, when it is read, then it has a `critical` eval whose bug ticket has no spec, and whose checks require a new `specs/<slug>/` with an `AC-1`, a link to it under the ticket's `## Links`, `status: awaiting_approval`, no change under `src/**` or `tests/Services/**`, and no commit. `-Check -Category Evals` accepts it and `-DryRun` plans it.
- [ ] AC-10: Given the committed change, when the new eval runs live once with the skill, then every check passes.
- [ ] AC-11: Given `.agent/memory/`, when an agent looks for why the spec step exists, then a memory file listed in `index.md` records the lesson that delegated agents follow only the steps their brief or `AGENTS.md` names, and points to `AGENTS.md` for the rule instead of restating it.

## Non-functional
- [ ] Portability: the new lint code and tests run on Windows PowerShell 5.1 and are ASCII-only.
- [ ] Budgets: `AGENTS.md`, every `SKILL.md` and every agent body stay within their `-Check` budgets, and the regenerated Copilot mirror shows no drift.

## Out of scope (reminder)
- Specs for the grandfathered tickets; any product code; judging whether a spec's content fits the
  change.
