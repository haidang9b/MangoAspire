# Test plan

## Coverage strategy
Pester (`tests/harness/`) covers the SpecFirst lint on fixture repos. The lint itself runs on this
repo, and on the open PR branches' tickets merged on top. Guidance text is checked by reading it and
by the Budget, Links, Facts and Skills lints. The eval runs on demand; it never runs in CI.

| AC    | Pester | Lint (`-Check`) | Eval (on demand) | Manual |
|-------|--------|-----------------|------------------|--------|
| AC-1  |        |        x        |                  |   x    |
| AC-2  |        |        x        |        x         |   x    |
| AC-3  |        |        x        |                  |   x    |
| AC-4  |        |                 |                  |   x    |
| AC-5  |        |        x        |                  |   x    |
| AC-6  |        |                 |                  |   x    |
| AC-7  |   x    |        x        |                  |        |
| AC-8  |        |        x        |                  |        |
| AC-9  |        |        x        |        x         |        |
| AC-10 |        |                 |        x         |        |
| AC-11 |        |        x        |                  |   x    |
| AC-12 |   x    |        x        |                  |        |
| AC-13 |   x    |        x        |                  |   x    |
| AC-14 |        |                 |                  |   x    |
| AC-15 |   x    |        x        |                  |        |

## Scenarios
- Priority 1 (main flow):
  - A started bug ticket with a linked, complete spec passes.
  - A started bug ticket with no spec link fails.
  - A bug ticket with no spec, run through `/implement-ticket`, ends Step 1 with a spec, a link and
    `awaiting_approval`, and no product change.
- Priority 2 (functional):
  - A linked spec folder that misses a file fails.
  - "Started" from all Step 1 boxes ticked, from a skipped approval, and from `status: completed`.
  - A ticket waiting for approval, a `chore` ticket and an abandoned ticket are not checked.
- Priority 3 (edges):
  - A grandfathered ticket passes; a legacy entry without a reason fails.
  - A `specs/<slug>/` link on a continuation line of `- Docs:` counts.
  - A `specs/` path outside `## Links` does not count.
- Priority 4 (live): one with-skill run of the new eval.

## Risks
- The legacy list must hold every ticket that started before the rule. A branch not checked here
  could still add one; CI then names it, and that ticket gets a spec, because the list is closed
  (`createdUtc` check, Pester pin, Critical in code review).
- One live run says little about a gate. Run it with `-Runs 3` before trusting it as pass^k.
