# Test plan

## Coverage strategy
Pester (`tests/harness/`) covers every deterministic behaviour on fixture repos and fake invokers.
It never calls `claude`. Eval sets cover what only a model session can show, and they run on demand.
One real session confirms the hook wiring.

| AC    | Pester | Lint (`-Check`) | Eval (on demand) | Manual |
|-------|--------|-----------------|------------------|--------|
| AC-1  |   x    |                 |                  |   x    |
| AC-2  |   x    |        x        |                  |        |
| AC-3  |   x    |        x        |                  |        |
| AC-4  |        |                 |        x         |        |
| AC-5  |   x    |        x        |                  |        |
| AC-6  |   x    |        x        |                  |        |
| AC-7  |   x    |                 |                  |        |
| AC-8  |   x    |        x        |        x         |        |
| AC-9  |   x    |                 |                  |        |

## Scenarios
- Priority 1 (main flow):
  - The hook prints the branch ticket's next step.
  - Each new check type passes and fails on fixtures.
  - A ticked AC without evidence fails `-Check`.
  - A critical eval that fails 1 of 3 runs fails pass^k.
- Priority 2 (functional):
  - The hook falls back to `current.json`.
  - An unwired hook script and a hook with no timeout fail `-Check`.
  - A read-only agent with `Edit` available fails `-Check`.
  - The baseline regression and new/missing rows show in the summary.
  - Kappa is computed on a known table.
- Priority 3 (edges):
  - The hook output stays within the 600-byte cap for a long title.
  - The hook keeps quiet for a completed ticket, a missing file, malformed JSON, or the eval switch.
  - Paths marked new don't fail `cited-paths-exist`.
  - A `VERDICT` written in prose, not on the last line, doesn't count.
  - A changed assertion counts as weakening only when it is removed or loosened.
- Priority 4 (live): one `claude -p` session shows the hook's line in its context.

## Risks
- The hook also runs inside eval sessions. The runner sets `MANGO_SESSION_CONTEXT=off`, and Pester
  asserts that the invoker sees it.
- Kappa means little below about 30 labels, so the summary says "uncalibrated" until then.
- `cited-paths-exist` uses heuristics to pull paths out of prose. A false failure shows up as a
  failed check with its evidence, so it can be read and fixed.
