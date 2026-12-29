---
name: slice-spec
description: Use when the user runs /slice-spec to break an approved spec that is too big for one session into vertical slices with blocking edges, in specs/<slug>/plan.md.
disable-model-invocation: true
---

# Slice Spec

Turn an approved spec into slices that can each be built, tested and reviewed on their own.

## 1. Check the spec

Read `specs/<slug>/`. If its `**Status:**` isn't `approved`, stop and ask for approval: slicing an
unapproved spec turns guesses into tasks. If an open question blocks some ACs, slice the rest and mark
the blocked slices `Waits on: OQ-n`.

## 2. Draft the slices

Read the code that the spec touches, then cut:

- **Vertical:** each slice carries one behaviour through every layer it needs (migration, handler with
  its validator, route, SPA, tests). A slice called "all the DTOs" or "the frontend" is horizontal, so cut
  it again.
- **Provable alone:** you can show it working and run its tests before the next slice exists.
- **One session:** one agent with a fresh context can finish it.
- **Riskiest first** where the order is free. A preparing refactor goes before the slices it makes easy.
- **Every AC lands in at least one slice,** and every slice names the ACs it proves. If a slice proves
  none, it is scope creep or the spec misses an AC.
- **Only what the spec decided.** A rule the spec doesn't state ("one review per customer") is a question
  for its owner, even when the answer looks obvious. List it above the slices and mark the slice that
  needs it `Waits on: <question>`. Leave your guess out of the slice.

**Contracts are the exception.** An integration event, a REST DTO that another service reads, or a column
that is still in use changes in three slices: add the new form beside the old, move the readers and
writers over, then remove the old form. Messages of the old shape may still sit in RabbitMQ when the new
code starts.

## 3. Agree on the cut

Show the numbered list: title, ACs, what blocks it, and what you can demonstrate when it's done. Ask
whether any slice is too coarse or too fine and whether each blocking edge is real. Skip the wait only
if the user approved the breakdown in advance.

## 4. Write `specs/<slug>/plan.md`

```markdown
# <Feature> — plan

Spec: `specs/<slug>/`. Work the slices with the `tdd` skill, in `Blocked by` order.

## Slice 1 — <what a user or service can do afterwards>
- **Proves:** AC-1, AC-3
- **Blocked by:** none
- **Touches:** <service, feature folder, page>
- **Test seam:** <from the spec's test plan>
- **Done when:** <the command or steps that show it>
```

Leave code out of the plan: it goes stale before the slice starts. A state machine or an event shape that
the spec already fixed is the exception.

Then add one task per slice to Step 2 of the ticket, and link the plan under `## Links` → Docs. A slice
that ships as its own pull request gets its own ticket, which links the same spec.

## 5. Work the plan

- **One at a time (default):** `/implement-ticket` takes the first slice with no open blocker.
- **In parallel, when the user asks for it:** only slices whose blockers are done and which touch
  different files. Read `.agent/memory/ops/delegation.md` first. Then, for each slice:
  - one subagent in its own git worktree, branched from the integration branch;
  - a brief that names the ticket, the approved spec, the slice, the `tdd` skill and a scratch subfolder
    of its own;
  - the `code-review` skill on its diff before you merge it into the integration branch.

  Only the lead starts the AppHost, and the e2e suite runs for one branch at a time. When every slice is
  in, run the full test suite and review the integration branch as a whole.
