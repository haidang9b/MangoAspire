# RCA report

With a ticket, save the report as `artifacts/rca.md` beside its `ticket.md` and put a two-line summary
under `### Root cause`. Without one, give the report in your reply and offer to open a `bug` ticket.

Write about the system, not about people: "the query had no cart filter", not who forgot it. Every
claim carries a `path:line` (from the repo root), a commit or a command's output. A claim without one goes
under Unknowns.

Copy from here:

```markdown
# RCA: <what users saw, in one line>

## Summary
<Who was affected, what happened, since when, and the root cause in one sentence.>

## Reproduction
<The one command, the minimised test code, and the failing lines of its output.>

## Causal chain
1. Symptom: <what the user saw>
2. because <...> (`path:line`)
3. because <...> (`path:line`)
4. Root cause: <the thing to change> (`path:line`)

- Trigger: <what has to be true for it to happen, and why it doesn't happen otherwise>
- Introduced by: <commit and date, or "always there">
- Proof: <what you flipped to turn the loop from red to green, with both outputs>

## Ruled out
- <a rival cause that would explain the symptom>: <the test or output that disproved it>

## Blast radius
- Data already wrong: <what, and how to find the rows, or "none">
- Same pattern elsewhere: <`path:line` hits from `git grep`, or "searched for X, none">

## Why it escaped
<The test, review step, validator or alert that should have caught it, and why it didn't.>

## Actions
| Action | Kind | Where |
|---|---|---|
| <smallest change that removes the cause> | Fix | `path` |
| <test that fails without the fix> | Regression test | `path` |
| <check that stops this class of bug> | Prevention | `path` |
| <repair of the wrong data, or "none needed"> | Data | |

## Unknowns
<What you could not verify and what would settle it, or "none".>
```

- **Root cause or trigger?** The trigger is the condition that exposed it: a second customer, a retry, a
  null. The root cause is what made that condition harmful. Fixing only the trigger leaves the bug.
- **More than one cause?** List each contributing cause with its own evidence. Don't force one line.
- **Prevention:** prefer a check that fails by itself (a test, a database constraint, a lint in
  `scripts/sync-agent-harness.ps1`) over a rule that someone has to remember.
