---
name: tdd
description: Use when about to write or change behaviour in src/ for a feature or a bug fix, or when asked for test-first work, red-green or a regression test. To cover code that already works, use create-unit-test.
---

# Test-Driven Development

One failing test, then just enough code to pass it, then the next. The test proves the behaviour only
if you saw it fail first.

## Seams: where the tests go

A seam is a public entry point where you can observe behaviour without reaching inside. The approved
`specs/<slug>/test-plan.md` already says which AC is tested where. Without a spec, name the seams in one
line each before you write the first test.

| Behaviour | Seam | Lives in |
|---|---|---|
| Business rule, command, query | The handler's `HandleAsync` with an EF InMemory `DbContext` | `tests/Services/<Service>.Tests/Features/` |
| Input rules | The command's `Validator` | The same file or a `*ValidatorTests.cs` beside it |
| Endpoint, authorization | The mapped route | `Routes/` in that test project |
| Integration event | The event handler, delivered twice | `IntegrationHandlers/` in that test project |
| Checkout saga | The orchestrator | `tests/Services/Mango.Orchestrators.Tests/Sagas/` |
| Shared infrastructure | Its public API | `tests/Mango.Infrastructure.Tests/`, `tests/EventBus.RabbitMQ.Tests/` |
| The SPA | A Playwright spec against the running AppHost | `tests/e2e/tests/` |

- The SPA has no unit test runner, so don't add one. If the AppHost can't run, say the AC has no
  automated test, verify with `pnpm --dir src/UI/mango-ui lint` and `build`, and give manual steps.
- EF InMemory has no transactions, unique indexes, foreign keys or locks. Behaviour that depends on
  them needs an e2e check, or a gap that you write down.

## The loop

Take one AC at a time, the riskiest first.

1. **Red.** Write one test, `Method_When_Condition_Then_Result`, for the next piece of behaviour. Run
   only that test:
   `dotnet test <TestProject>.csproj --filter "FullyQualifiedName~<Class>.<Method>"`.
   It must fail **on its assertion**, because the behaviour is missing. A compile error isn't red yet:
   add the empty type or member, then run again. If it passes, the behaviour already exists or the test
   is wrong; find out which.
2. **Green.** Write the least code that passes. Leave out options and cases that no test asks for.
3. **Check.** Run the whole test project. Fix what broke in the code, not in the assertions.
4. **Record.** Quote the red line and the green line. They are the evidence for the AC.

Then start again with what this cycle taught you. Don't write all the tests first: a batch tests the
design you imagined.

When the ACs are done, run `dotnet test` on each affected project. Restructuring comes after green and
review (the `code-review` skill), as its own change with the same tests passing.

## A test worth keeping

- It reads like a rule of the shop, and it survives a refactor that keeps the behaviour.
- **Expected values come from the spec or a worked example,** as literals. An expectation computed the
  way the code computes it can't disagree with the code.
- **Mock only what this service doesn't own:** another service's client, the event bus, the clock, the
  current user. Use the real handler, validator and `DbContext`.
- `Verify(...)` is for effects that leave the service, such as a published event. A call count between
  your own classes breaks on refactoring and proves nothing.
- Seed more than one of each thing (two users, two carts) when the code filters by owner.
- For a bug fix, the test is the minimised repro and fails on the unfixed code.

`references/good-tests.md` has good and bad pairs in this repo's style. Read it before the first test in a
project you haven't tested before.
