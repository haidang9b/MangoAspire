---
name: run-tests
description: Use when running the .NET test suite (full solution, one project, or a single method) and triaging any failures.
---

# Instructions

1. From the repository root, run the full suite: `dotnet test MangoAspire.sln`.
   - For a single project: `dotnet test tests/Services/Products.API.Tests/Products.API.Tests.csproj`.
   - For a single class/method, add `--filter "FullyQualifiedName~<Class>.<Method>"`.
2. Capture the output. If there are failures, read the error logs, locate the failing test and the
   code under test, and propose a fix (follow AGENTS.md conventions).
   - Fix the code under test, not the test. Never delete, loosen or skip an assertion to get a pass,
     and never re-run a failing test hoping for a different result.
   - If the test itself is wrong, say why before changing it.
3. Report a concise "Passed / Failed / Skipped" summary to the user, plus any proposed fixes. Take
   the counts from the `dotnet test` summary line of this run, not from memory.

## Notes

- Test stack: **xUnit + Moq + Shouldly** (see `.claude/rules/backend-testing.md`).
- There is **no frontend test runner** configured for `src/UI/mango-ui` (see AGENTS.md). Do not invent
  `npm`/`pnpm` test commands. For frontend changes, run `pnpm --dir src/UI/mango-ui lint` and
  `pnpm --dir src/UI/mango-ui build` instead.
