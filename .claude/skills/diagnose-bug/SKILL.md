---
name: diagnose-bug
description: Use when something is broken, failing, flaky, slow or wrong and its cause isn't proven yet, or when asked to debug, find a root cause, or write an RCA or post-mortem. Load it before proposing a fix.
---

# Diagnose Bug

From a symptom to a proven root cause, then either an RCA report or a fix that a regression test
locks in. If you skip a phase, say which and why.

## Pick the exit

| Asked for | Phases | Done when |
|---|---|---|
| RCA only ("why did…", "find the cause", "don't fix yet") | 1–4, 6 | Every section of `references/rca.md` is filled and `src/` is unchanged |
| A fix | 1–6 | A regression test went red, then green, and the root cause is recorded |

In a `bug` ticket, phases 1–4 are Step 1: they fill `### Repro` and `### Root cause` and feed the
spec. Phase 5 waits for the approved spec and fix plan.

Before phase 1, read `.agent/memory/index.md` and the domain file it lists for the area: the cause may
be a recorded gotcha. Write `<REDACTED>` over tokens, connection strings and card or personal data in
everything you show or save.

## Phase 1 — Build a loop that goes red

The loop is **one command that fails because of this bug**. With it, finding the cause is mechanical.
Without it, reading code only produces theories. Choose the cheapest seam that reaches the bug from
`references/feedback-loops.md`.

Done when you have run the command, can quote its output, and it is:
- **red-capable:** it asserts the user's exact symptom, so it fails now and passes once fixed;
- **deterministic:** the same verdict every run. For a flaky bug, loop or stress the trigger until it
  fails often enough to compare runs;
- **fast:** seconds, so one test project with `--filter`, not the solution;
- **unattended:** no human click in the middle.

No red command, no phase 3. If you can't build one, stop: list what you tried and ask for what is
missing (access to the environment, a redacted log or trace, or leave to add temporary logging).

## Phase 2 — Minimise

Check that the red is the user's failure, not a neighbour of it. Then cut rows, inputs, callers and
config one at a time, re-running after each cut, until removing anything that is left turns it green.

## Phase 3 — Hypothesise

Write 3–5 ranked hypotheses before testing any, each with a prediction: "if X is the cause, changing Y
turns the loop green". Drop one that predicts nothing. If the bug is new, `git log --oneline -- <path>`
is a cheap source. Show the list, then go on with your own ranking if nobody answers. When the first
one fits, still disprove its strongest rival: a cause that fits is not yet the only one that does.

## Phase 4 — Prove the cause

`src/` in the user's checkout stays as it is until phase 5: a probe that can't be undone cleanly is a
change nobody asked for. Test one prediction at a time, from the test side: change the row, input or
setting, or run the corrected expression in the test beside the real one. A probe that needs a code
change (a log line, a trial fix) goes in a throwaway worktree (`git worktree add --detach <temp folder>`),
with any log line tagged `[DEBUG-a4f2]`. For slowness, measure a baseline first.

The cause is proven when all three hold:
1. Flipping it flips the loop: red with it, green without it. In a fix, phase 5 completes this proof.
2. It explains every reported symptom, including when the bug does **not** happen.
3. Each link from symptom to cause has a `path:line` or a command's output behind it.

Keep asking why until you reach something a person can change: a missing filter, an unchecked
assumption, an absent constraint. "The value was null" is still a symptom.

## Phase 5 — Fix, regression test first

1. With the `tdd` skill, turn the minimised repro into a test at a seam where the bug really happens.
   If every seam you have is too shallow (EF InMemory for a lock or a unique index), say so: use a
   higher one, or record the gap. A test that can't fail for this bug is false comfort.
2. Watch it fail on the unfixed code, for the reported reason.
3. Make the smallest change that removes the cause rather than hiding the symptom.
4. Watch it pass, then run its whole test project and the phase 1 loop on the original scenario. Quote
   the failing line and the passing line in your report.
5. `git grep` for the same mistake elsewhere. Report what you find; fix only what the plan covers.

## Phase 6 — Clean up and record

- [ ] `git grep -n "DEBUG-" -- src tests` shows none of your probes; throwaway files and worktrees are
      gone.
- [ ] RCA only: `git status --short -- src tests` lists nothing of yours, checked before you write the
      report. The repro test's code lives in the report, ready for the fix ticket.
- [ ] The root cause is in the ticket's `### Root cause` and, for a fix, in the commit body.
- [ ] A report from `references/rca.md` exists if one was asked for, or if the bug reached users' data,
      money or access.
- [ ] You named the cheapest check that would have caught it (a test, a validator, a database
      constraint, a lint) and proposed it as a follow-up.
