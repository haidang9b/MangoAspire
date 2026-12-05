---
name: code-review
description: Use when reviewing new code before merging, auditing existing code for vulnerabilities, or checking performance and idiomatic-usage concerns in this repo's C#/.NET or React code.
---

# Code Review

Analyze code for quality, performance, and security issues: new code before merging, an audit of
existing code for vulnerabilities, or a structure/maintainability pass. Not for writing new feature
code. Review only: never edit files during the review itself.

## Inputs

| Input | Required | Description |
|-------|----------|-------------|
| Code, file path, or "the current changes" | Yes | What to review. For current changes, read `git diff` and `git diff --staged`. If both are empty, there is nothing to review: say so and end with `VERDICT: blocked`. An empty diff is a tooling problem, such as the wrong folder or an already-committed change, never an approval. |
| Spec | No | `specs/<slug>/acceptance-criteria.md`, if the change implements a spec: check each AC is met |
| Focus | No | E.g. security or performance |

## Workflow

1. **Load the rules.** Read `references/rules.md`: the security, architecture, performance and
   idiomatic rules for the backend (C#/.NET) and frontend (React, JS, CSHTML, HTML).
2. **Understand the structure.** What the code does and what it depends on. Check it against the
   repo guardrails: Vertical Slice Architecture, `DbContext` directly in handlers (no repository
   layer), no cross-slice calls, FluentValidation validator for every command, `ResultModel<T>`,
   `DataVerificationException` for business errors.
   **Spec first:** if the change implements a `feature`, `bug` or `security` ticket (named by the
   branch, the diff or the user), open its `.agent/tickets/<ID>/ticket.md`. Each of these is
   **Critical**:
   - no `specs/<slug>/` linked under `## Links`, unless `scripts/harness/spec-first-legacy.txt`
     already lists the ticket;
   - the spec came after the code: the oldest commit that
     `git log --reverse --format=%h origin/master..HEAD -- specs/<slug> src` lists must add the
     spec and touch no `src/` file;
   - an AC ticked `[x]` without an `- Evidence:` sub-item;
   - a diff that adds a line to `scripts/harness/spec-first-legacy.txt`, which is closed.

   `-Check -Category SpecFirst,Specs` finds the first and the third.
3. **Security.** Hardcoded secrets, injection (SQL, XSS), authentication/authorization on new
   endpoints, secure data storage.
4. **Performance and quality.** Bottlenecks, needless allocations, missing `AsNoTracking()` on
   reads, deviations from C# 15 / React 19 idioms, dead code, testability.
5. **Verify.** Before reporting a finding, open the file at the line it names, and check guardrails
   with the searches in `references/rules.md` section 5. Pre-existing code the diff doesn't touch is
   not a finding about this change.
6. **Report.** Group findings by **Backend** (Vertical Slice / C#) and **Frontend** (Context /
   hooks), each ranked **Critical**, **Warning** or **Suggestion**, with `path:line` and a concrete
   fix (an idiomatic code example where useful). If a spec was given, list each AC as met or not met.
   Add a **Not checked** line naming anything you did not run or could not verify, such as the
   build. Make the **last line** of the report exactly one of:
   - `VERDICT: approve` when there are no Critical findings;
   - `VERDICT: changes` when there is at least one Critical finding;
   - `VERDICT: blocked` when there was nothing to review or the review could not be completed.
7. **Fix loop (only when the user asks).** Offer to apply the fixes, such as modernization like
   primary constructors. After applying any, verify with `dotnet build MangoAspire.sln` and
   `pnpm --dir src/UI/mango-ui lint`.

## Common Pitfalls

| Pitfall | Solution |
|---------|----------|
| Focusing only on syntax | Look for architectural and structural issues too. |
| Being vague | Specific, actionable fixes with code examples. |
| Flagging a correct change | Say plainly when there are no Critical findings. |
| Citing a line from memory | Open the file first; a `path:line` that doesn't exist sends the reader nowhere. |
| Verdict buried in prose | The verdict is read only from the last line, `VERDICT: <word>`. |
| Editing during review | Report first; change code only when the user asks. |
