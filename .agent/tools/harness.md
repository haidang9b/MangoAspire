# Agent harness — layout, Copilot mirror and lint

`.claude/` is canonical. Claude Code reads `.claude/{rules,skills,agents}`; VS Code Copilot reads
`.claude/skills` natively. `scripts/sync-agent-harness.ps1` generates only what Copilot can't read
from `.claude/`:

| Source (canonical) | Generated mirror | Transformation |
|---|---|---|
| `.claude/rules/**/*.md` | `.github/instructions/**/*.instructions.md` | `paths:` → `applyTo: "<globs joined by ,>"`; body copied |
| `.claude/agents/*.md` | `.github/agents/*.agent.md` | frontmatter reduced to `name` + `description`; body copied |

Generated files carry a `<!-- GENERATED from .claude/ ... -->` banner. Never hand-edit them: edit the
source and re-run the script. Write mode deletes and regenerates **only** `.github/instructions/` and
`.github/agents/`; `.github/workflows/` is never touched.

## Commands

- Sync: `pwsh ./scripts/sync-agent-harness.ps1` (Windows PowerShell 5.1: `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/sync-agent-harness.ps1`).
  It prints a context report:

  ```text
  AlwaysOnBytes: 4557  ModelSkillCount: 8  UserSkillCount: 7  SkillListingChars: 1443
  ```

- Lint: add `-Check`, optionally with `-Category A,B`. It exits 1 on any finding. CI runs it.
- Tests: `Invoke-Pester -Path tests/harness` (Pester 5+).

## Lint categories

| Category | Enforces |
|---|---|
| Budget | `AGENTS.md` ≤ 4,096 B · `CLAUDE.md` ≤ 1,024 B · always-on (`CLAUDE.md` + `@`-imports + rules without `paths`) ≤ 5,120 B |
| Rules | ≥ 1 glob in `paths`, quoted when it starts with a YAML indicator such as `*`, no prose, ≤ 4,096 B. A rule without valid `paths` loads in every session |
| Skills | name = folder; description starts `Use when`, ≤ 300 chars; `SKILL.md` ≤ 6,144 B; ≤ 8 model-invocable; user-only skills referenced by path, never by bare name |
| Agents | name = file; description ≤ 300 chars; body ≤ 3,072 B; declares `tools` or `disallowedTools`; an agent whose text says it doesn't edit files has no Edit, Write or NotebookEdit (shell and MCP tools are not covered) |
| Hooks | every `.claude/hooks/` script is wired in `.claude/settings.json`, every wired path exists, every command hook has a `timeout`, and `.ps1` hooks are ASCII |
| Links | backticked repo paths resolve (harness files); relative markdown links resolve (harness files + `specs/`) |
| Staleness | retired terms and paths, matched case-sensitively on word boundaries |
| Drift | the `.github/` mirror equals a fresh generation, ignoring line endings |
| Facts | backticked symbols and packages exist in the source corpus, or are in `scripts/harness/facts-allowlist.txt` with a reason |
| Specs | each `specs/<slug>/` has the 3 files, a valid `**Status:**`, unique `AC-n`, and a test plan mapping exactly those ACs. Each ticked `[x]` item has an indented `- Evidence:` sub-item with a backticked citation. Every test cited after `Pester:` is the title of a real `It` under `tests/`, found with the PowerShell parser, so text inside strings doesn't count. Placeholder titles are filled from their `-TestCases`. Every cited `X_When_Y_Then_Z` test exists |
| SpecFirst | every ticket has one of the six kinds. A `feature`, `bug` or `security` ticket that has started implementation links `specs/<slug>/` under `## Links` (a path, a relative markdown link or a Windows path; not inside a comment or fenced block), and that folder has the 3 spec files. Started means `status: completed`, a ticked box after Step 1, or Step 1 done (its heading or every task ticked; a skipped task counts). A step heading is a `- [ ]` or `* [ ]` item or a `###` heading starting `Step N`, bold or not; with no step heading, or no `## Steps`, any ticked box counts. Tickets that started before the rule are listed, each with a reason, in `scripts/harness/spec-first-legacy.txt`. The list is closed: an entry whose ticket here was created on or after 2026-12-05, or has no real `createdUtc`, is a finding, and Pester pins its 11 IDs |
| Evals | each `tests/skill-evals/<skill>/evals.json` parses, names an existing skill, and uses known check types |
| E2e | the What runs table in `tests/e2e/README.md` has a row for every `*.spec.ts` and `*.setup.ts` under `tests/e2e/tests/`, and none for a file that is gone |

The **harness files** scanned are `AGENTS.md`, `CLAUDE.md`, `.claude/**/*.md`, `.agent/README.md`,
`.agent/tools/*.md` and `.agent/memory/**/*.md`. Specs are excluded from Facts and Staleness
because they describe code that doesn't exist yet.

## Facts lint

AI-written guidance goes stale silently: a rule once mandated a UI library the SPA doesn't use, and
memory described a project that doesn't exist. The Facts lint takes identifier-shaped backticked tokens (shapes like Name, Name.Member, Name<T>,
Name(), useX and @scope/pkg) and requires each to appear in the code. It skips:
- fenced blocks;
- file names;
- acronyms;
- lowercase words.

When a name is legitimately absent, such as an anti-pattern being warned against or an illustrative
example, allowlist it with `Token  # reason`. Prose claims without backticks are not checked.

## SessionStart hook

`.claude/hooks/session-context.ps1` runs on startup, resume, clear and compact. Claude Code adds its
stdout to the session's context. It prints:
- the open ticket named by the branch, or else by `.agent/state/current.json`;
- that ticket's kind, status and title;
- its first unchecked step and task.

It reads only facts from disk and gives no instructions. Output is capped at 600 bytes, which counts
toward the always-on budget in practice. It prints nothing when no open ticket exists, and nothing when
`MANGO_SESSION_CONTEXT=off`, which the eval runner sets. Any error prints nothing and exits 0.

It runs through Git Bash, the default hook shell on Windows, as
`powershell -File "$CLAUDE_PROJECT_DIR/..."`. The schema's `"shell": "powershell"` would need `pwsh`,
which this machine lacks. Tests: `tests/harness/SessionContext.Tests.ps1`. To review or disable it,
use `/hooks`.

## Code

- `scripts/harness/AgentHarness.psm1` — mirror, drift, lint, context report.
- `scripts/harness/SkillEval.psm1` — skill output evals (see `.agent/tools/skill-evals.md`).
- `.claude/hooks/session-context.ps1`: the SessionStart hook.
- `tests/harness/*.Tests.ps1` — Pester tests on fixture repos.

Everything must run on Windows PowerShell 5.1 and PowerShell 7. Keep scripts ASCII-only (5.1
reads BOM-less files as ANSI), and avoid `??`, `?.` and the ternary operator. Before reading `.Count`,
wrap the whole expression, including an `if` statement, in `@()`. In 5.1 a single object has no
`.Count`, and `ConvertFrom-Json` emits an array as one object. Name helpers Verb-Noun, tests
included: a built-in alias runs instead of a function with the same name (a helper named `ac` calls
`Add-Content`).
