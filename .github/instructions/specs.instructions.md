---
applyTo: "specs/**/*.md"
---

<!-- GENERATED from .claude/ by scripts/sync-agent-harness.ps1 - do not edit directly -->

# Feature specs (agentic-devkit format)

- Each feature has `specs/<slug>/` with `spec.md`, `acceptance-criteria.md` and `test-plan.md`, copied from `specs/_template/`. A `design.md` or `plan.md` may sit beside them.
- `spec.md` carries exactly one status line: `**Status:** draft`, `in-review`, `approved` or `shipped`. The lifecycle is draft → in-review → approved (by the user) → shipped.
- ACs are `- [ ] AC-n: Given … when … then …`, observable and testable. Undecided points go under Open questions, never into an AC.
- Open questions are `- [ ] OQ-n: <question> — owner: <who>` lines. Each has an `## OQ-n` block in `open-questions.md`, written with the `analyze-open-questions` skill; delete the file when there are none. Tick an OQ only once the user says who decided; its block then reads `**Status:** decided — <who>, <date>, <where>: <decision>` with a `**Traced to:**` line naming its ACs.
- Never renumber an approved AC; append new ones instead.
- `test-plan.md` maps **every** AC id in its coverage table, and no undefined ones.
- Tick an AC `[x]` only with cited evidence: a test name, or a command plus its output line. Put the evidence on an indented `- Evidence:` sub-item, with each test or command in backticks. `-Check` verifies that every cited test exists.
- Check with `scripts/sync-agent-harness.ps1 -Check -Category Specs`.
