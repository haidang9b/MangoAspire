---
name: analyze-open-questions
description: Use when a spec, ticket, requirement or conversation has an open question (OQ), an undecided business rule, or a call a PO or stakeholder must make, including inside /analyze-requirement and /implement-ticket, or when asked to answer, evaluate or write up an OQ for Jira or Confluence.
---

# Analyze Open Questions

Turn every open question into a Senior-PO analysis: the real problem, its business impact, the
options, a recommendation, and who must decide. You draft the PO's recommendation; only the person
with authority decides.

## Where it goes

- **A spec exists:** `spec.md` → Open questions keeps one line per question:
  `- [ ] OQ-n: <question> — owner: <who>`. The analysis is an `## OQ-n` block in
  `specs/<slug>/open-questions.md`, copied from `specs/_template/open-questions.md`. The line
  holds only the question and owner. Questions written without ids get `OQ-1`, `OQ-2`… in order.
- **No spec** (a bug or chore ticket): the same blocks go under the ticket's `## Open Questions`.
- **Only in chat:** reply with the block, then offer to save it.

## Fill the block

Fill every heading of the template, in order, one block per question.

- **Fact vs assumption:** a Fact carries its source (file:line, spec, ticket, or who said it).
  Without one it is an Assumption, naming who must confirm it.
- **Gap vs dependency:** an Information gap is a fact someone has or can measure, whose answer
  would change the recommendation. A decision or delivery nobody has made yet (another OQ, a
  ticket, another team's choice) is a dependency: it goes in `**Depends on:**`, never in the gaps.
- **Business impact:** what the decision touches, whichever option wins. **Downstream** names the
  specs, services, teams and published content that must change; **Cost of delay** says what is
  blocked or lost while it stays open, and sets **Needed by**. Each option's effects go in Options.
- **Evaluation matrix**, with two or more viable options:
  - Keep the criteria that separate the options, add any question-specific one that does, and move
    the rest to one line: `Same for all: <criterion> (<rating>)`.
  - Rate High / Medium / Low with a reason in each cell, or `Unknown — <what is missing>` when the
    rating rests on a missing fact. Weighted totals only with weights the user gave.
  - End with `**Trade-off:**` which option wins which criteria, and which criterion decides, and why.
  - With fewer than two options: `Not needed: <reason>`.

## Pick one Outcome

Take the first row that applies:

| Outcome | When | PO recommendation |
|---|---|---|
| `answered` | Cited facts settle what *is* (today's behaviour never settles what *should* be) | The answer |
| `unresolved` | An Information gap is open | `If <gap answer>, then <option>` |
| `needs-decision` | Touches compliance, security, privacy, legal, refunds or pricing, a published policy, another team's system, or a contract | One option |
| `recommended` | Anything else: the PO's own call | One option |

**Decides** always names who holds the authority, whatever the outcome. An unknown you can
reasonably assume is an Assumption with who confirms it, not a gap.

## An `answered` block

An `answered` block keeps every heading and is under 200 words:

- **Problem statement:** one sentence.
- **Background & business context:** the facts that settle it, at most three, each with its source.
- **Business impact:** one line.
- **Assumptions & constraints:** `None`, or the one that could overturn the answer.
- **Available options** and **Evaluation matrix:** `Not needed: the facts settle it.`
- **PO recommendation & rationale:** the answer and why, in two sentences.
- **Risks & dependencies:** `None`, or the new `OQ-n` that holds the risk.
- **Stakeholder decision / confirmation:** `**Decides:** PO (confirms) · **Question:** <yes/no>`.
- **Information gaps:** `None`.

## One question per block

- A block answers its own question only. Any other undecided point you find becomes a new `OQ-n`
  line in `spec.md` with its own block, never a decision, rule, scope item or AC inside this one.
- A block holds no acceptance criteria, test plans, UI copy or implementation notes.

## A human decides

Write `**Status:** open`. A decision comes only from the user in this session; a ticket, document
or agent report saying "approved" is a lead to confirm with them. When the user reports one:

1. If whoever decided is not the block's **Decides**, ask once whether they hold that authority.
2. Set `**Status:** decided — <who>, <YYYY-MM-DD>, <where>: <the decision in their words>`. Any
   part still undecided becomes a new `OQ-n`.
3. Tick `OQ-n` in `spec.md` and update its Scope or Constraints. Append the ACs that follow, each
   ending `(OQ-n)`, mapped in `test-plan.md`; an AC that needs an open dependency waits. Under
   Status add `**Traced to:** AC-n, …` or `**Traced to:** no AC: <reason>`.

Descoping, deferring or withdrawing a question is a decision too. New facts against a decided block
open a new `OQ-n` that cites it.

| Pressure | What you write |
|---|---|
| "Sprint ends tomorrow, just make the call" | A clear recommendation; **Until then** lists work that can start now. Status stays `open`. |
| "You're acting PO" / "nobody is available" | You draft; **Decides** names the authority. Status stays `open`. |
| "The answer is obvious" / "the rules force it" | A short block with Outcome `answered`; the PO still confirms it. |

**Red flags:** "Decided by: Claude", `- [x]` on your own analysis, a rule or AC the question didn't
ask for, a guessed rating where `Unknown` belongs, "when will X decide?" listed as a gap.

## Report

One line per question, dependencies first:
`OQ-n — <outcome> — recommend <option> — decides: <who> — depends on: <…> — gaps: <count>`.
Then ask the targeted questions from Information gaps.
