---
name: grill-requirement
description: Use when the user runs /grill-requirement to sharpen a rough idea, requirement or plan by interview before a spec is written.
disable-model-invocation: true
---

# Grill Requirement

Interview the user until you both hold the same picture of the work, then hand it to the spec. Nothing
is written to the repo during the interview.

## Before the first question

Finding facts is your job, so never ask for something you can look up. Read
`.agent/memory/index.md` and the domain files for the area, the slices and pages involved, and any spec
under `specs/` that already covers part of it. Tell the user in a few lines what exists today.

## Rounds

Treat the work as a tree: each decision opens the decisions that depend on it. The **frontier** is every
decision whose prerequisites are settled.

1. Ask the whole frontier in one round, numbered, each question with your recommended answer. Word it
   so that "yes" accepts the recommendation.
2. Wait for the answers. Don't answer for the user.
3. Work out the new frontier and ask again. A question that depends on one still open waits for a later
   round.

```text
**Q1 — <title>.** <The question, with options if there are any.>
Recommended: <your answer, and why in one sentence>
```

## What to press on

- **The outcome.** Who does something differently when this ships, and how would you notice?
- **Words.** If a term is vague or clashes with the code, propose one name and use it from then on. "You
  said order; the code has a cart until checkout and an `OrderHeader` after it. Which one?"
- **Contradictions.** If the code disagrees with what the user says, show the `path:line` and ask which
  is right.
- **Concrete cases.** Invent one that hurts: two tabs, a retried request, a price that changes in
  between, a coupon that expires during checkout, a signed-out visitor, a Vietnamese shopper.
- **The edge of the work.** What is deliberately not included?
- **What can't be undone.** Data migrations, integration events other services already consume, and
  anything customers will come to rely on.

A decision that belongs to someone else, such as a PO, stays open: record it as an open question with
its owner.

## Finish

The interview is over when the frontier is empty. Summarize the decisions, what is out of scope and
the open questions, and ask the user to confirm. Once they do, read and follow
`.claude/skills/analyze-requirement/SKILL.md` to write `specs/<slug>/`, with this summary as the
requirement. If the work is clearly too big for one session, say that `/slice-spec` comes after the
spec is approved.
