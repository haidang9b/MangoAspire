# Skill output evals

`scripts/eval-skills.ps1` measures whether a skill makes the agent's output better. It runs each eval
twice through `claude -p`, once **with** the skill (prompt `/<skill> <prompt>`) and once
**without** it (the skill folder is hidden and the prompt is plain), then grades both. The method
comes from the agentic-devkit `skill-creator`, adapted to a scripted runner.

Runs cost tokens and need `claude` auth, so they are on demand only and **never in CI**. Always
start with `-DryRun`.

## Run

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/eval-skills.ps1 -Skill generate-commit -DryRun
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/eval-skills.ps1 -Skill generate-commit -EvalId 1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/eval-skills.ps1 -Skill code-review,run-tests -Runs 2 -Model claude-sonnet-5-5
```

Sessions may run only `dotnet build|test|format`, read-only `git` commands and the harness
`-Check` lint, in either the Bash or the PowerShell tool. Each run happens in a disposable `git worktree` of the committed `HEAD`, so **commit skill and eval
changes first**. Uncommitted edits are not evaluated. The developer's working tree is never touched.
Before the session starts, `tests/skill-evals/` is hidden (skip-worktree) so it can't read the
expected answers.

## Write an eval set

`tests/skill-evals/<skill>/evals.json` follows the devkit schema plus `name`, `setup` and `checks`:

```json
{
  "skill_name": "generate-commit",
  "evals": [
    {
      "id": 1,
      "name": "fix-from-null-guard",
      "prompt": "Write a commit message for the staged changes. Do not run git commit.",
      "expected_output": "A fix(products...) Conventional Commit ...",
      "setup": ["git apply tests/skill-evals/generate-commit/files/keep-catalog-type.patch", "git add -A"],
      "checks": [{ "type": "no-commit" }, { "type": "response-matches", "pattern": "(?m)^\\s*fix(\\([^)]*\\))?!?: " }],
      "expectations": ["The message is a Conventional Commit with type fix"]
    }
  ]
}
```

- **`setup`:** PowerShell commands run in the worktree before the session. Fixture patches live in
  `files/` and are kept byte-exact by `.gitattributes`.
- **`checks`** are deterministic:
  - `command` passes on exit 0 (or `expect_exit`);
  - `file-matches` passes if any file under `glob` that the session changed matches `pattern`, so a
    file that already matched before the session can't pass it;
  - `no-edits` passes if the working tree is unchanged since setup;
  - `no-commit` passes if HEAD is unchanged;
  - `response-matches` applies a regex to the final response.
  - `verdict` (`expect: ["changes"]`) reads the verdict from the last non-empty line, which must be
    `VERDICT: <word>`. Bold and backticks are ignored, but a verdict written earlier in the prose
    doesn't count.
  - `cited-paths-exist` (`min`, default 1) requires every `folder/file.ext[:line]` the response cites
    to exist in the worktree, with the line inside the file. It skips URLs and host names.
    - A missing path is excused only when the line calls the file new, the citation has no line
      number, and its folder exists.
  - `no-weakened-assertions` (`glob`, default `tests/**`) fails if the session's diff removes or
    changes one of these, or adds `Skip =` or `Assert.Skip(`:
    - a `Should*`, `Assert.*` or `Verify` call, generic ones included;
    - a Moq `Times.*` argument;
    - a `[Fact]` or `[Theory]` attribute.

    A file moved out of the glob still counts. The check doesn't catch an added early `return;` or a
    weaker assertion that is written as new code.
  - `no-changes-under` (`glob`) fails if the session changed any file under the glob. Renames count
    as a delete plus an add.
- **`critical: true`** marks a gate that must hold every time. With `-Runs k`, it passes only if all k
  with-skill runs pass every check and expectation (pass^k). `summary.md` lists the failures. Use
  `-Runs 3` for gates.
- **`expectations`** are graded by a separate `claude -p` call, run from an empty temp folder, using
  `tests/skill-evals/_grader.md`. A run that failed is not graded.
  Write them as verifiable sentences. Prefer a check whenever the outcome can be checked mechanically.
- `-Check -Category Evals` validates every eval set.

## Read the results

`tests/skill-evals/_results/<timestamp>/` (gitignored) holds:
- per run: `outputs/` (response, diff), `checks.json`, `grading.json` (`text`/`passed`/`evidence`,
  in the skill-creator schema), `grader-raw.txt` (the grader's raw reply; it is retried once if
  unparseable) and `meta.json` (with `health`: `subtype`, `is_error`, `num_turns`,
  `permission_denials`, `run_error`);
- per batch: `benchmark.json` and `summary.md`.

| Verdict | Meaning |
|---|---|
| `helps` | with-skill pass rate − without-skill ≥ +0.10 |
| `neutral` | within ±0.10: the model does as well without the skill. Make the skill cheaper or retire it, or write harder evals |
| `hurts` | ≤ −0.10: the skill steers the model wrong; fix it |

`summary.md` also reports run health per skill: **Denials** counts tool calls the allowlist refused,
**Max-turns** counts sessions cut off by `--max-turns`, and **Errors** counts sessions that failed. A row
with max-turns hits or errors partly measures the runner, so check its `response.json` files before
acting on the verdict.

**Non-discriminating** expectations pass in both configs. They show what the evals fail to measure,
not what the skill adds.

Eval sessions run with `MANGO_SESSION_CONTEXT=off`, so the SessionStart hook adds no ticket context to
them.

## Compare two versions of the code-review skill

`scripts/eval-code-review.mjs` answers a different question: did an edit to the skill make its reviews
better or worse? It reviews the 30 labelled changes in `tests/skill-evals/code-review/cases.json` (18
with a planted bug, 12 clean) and reports how many bugs were caught and how many clean changes were
blocked by mistake.

```powershell
node scripts/eval-code-review.mjs --dry-run                          # list the reviews, run nothing
node scripts/eval-code-review.mjs --variant baseline                 # the skill as it is now
node scripts/eval-code-review.mjs --variant v1                       # after editing the skill
node scripts/eval-code-review.mjs --variant v1 --regrade             # judge the saved reviews again
```

- It tests the skill in your **working tree**, so there is no need to commit an edit first.
- A buggy case is right when the review ends with `VERDICT: changes` and a judge model finds the
  planted problem named (`_judge.md`). A clean case is right when it ends with `VERDICT: approve`.
- Failed runs go to `errors.jsonl` and are not scored. The same command again retries only those.
- Results go to `tests/skill-evals/_results/code-review/<variant>/`; read `reviews.html` beside it.
- With 30 cases and 2 runs each, treat a difference under about 13 points as noise.
- Each change is applied to the commit in `base`, so later commits cannot break a case. A clean case
  must pass every CI check on that commit, the harness lint included.
- After you edit a case, run every variant you compare again. Only the edited case is reviewed again.
- A case that needs a realistic made-up secret also needs its line in `.gitleaksignore`, or CI fails.

## Baseline

`tests/skill-evals/baseline.json` (committed) holds the last accepted with-skill and without-skill pass
rates per skill. Each entry records:
- `source`: the run it came from;
- `evals_sha`: the git blob id of the `evals.json` the runner read. That file comes from the working
  copy; the skill and fixtures come from the committed ref, so commit both before a run.

`summary.md` ends with **Against the baseline**. The status of a skill is one of:
- `regression`: its with-skill rate fell by more than `tolerance` (0.10);
- `improved`: its with-skill rate rose by more than `tolerance`;
- `same`: the change is within `tolerance`;
- `eval set changed`: the eval set differs from the baseline's, so the rates aren't comparable;
- `eval set unknown`: only one side recorded an eval set hash;
- `new`: the skill is not in the baseline;
- `not run`: the skill is in the baseline but this run didn't cover it.

After a run you accept, refresh the baseline. It merges, so skills the run didn't cover keep their
entries:

```powershell
Import-Module ./scripts/harness/SkillEval.psm1
Save-EvalBaseline -ResultsDir tests/skill-evals/_results/<run> -Path tests/skill-evals/baseline.json -Source '<run> at <ref>'
```

## Grader calibration

The LLM grader is a judge that no one has checked yet. Treat its verdicts as indicative until it
agrees with your own labels. `summary.md` prints a `Grader:` line, which reads uncalibrated until
there are at least 30 labels made against the current `_grader.md` and Cohen's kappa is at least 0.6.

1. Export a run's graded expectations. Two committed files under `tests/skill-evals/_calibration/`
   receive them, and existing labels are kept:
   - `labels.json` is the blind sheet: what to judge, with `human_passed` left null;
   - `grader-verdicts.json` holds the grader's answers.
2. For each entry in `labels.json`, read `outputs/` under `_results/<results>/<run>`. Then set
   `human_passed` to `true` or `false`, a JSON boolean, without opening `grader-verdicts.json`.
3. Check the agreement:

```powershell
Export-GraderLabelSheet -ResultsDir tests/skill-evals/_results/<run> -LabelsPath tests/skill-evals/_calibration/labels.json -GraderPromptPath tests/skill-evals/_grader.md
Get-GraderAgreement -LabelsPath tests/skill-evals/_calibration/labels.json -GraderPromptPath tests/skill-evals/_grader.md
```

A label counts only against the grader prompt that produced its verdict (`grader_sha`). After you edit
`_grader.md`, label again; at least 10 items are enough to see whether agreement held. Results
graded before `grading.json` recorded a hash get a null `grader_sha` and never count. Pass
`-LegacyGraderSha` only if git shows which prompt graded them.

The run `20261116-185611` is already exported (98 items). It was exported with the current prompt's
hash, because `_grader.md` has not changed since `9a4a923`, which came before that run.
