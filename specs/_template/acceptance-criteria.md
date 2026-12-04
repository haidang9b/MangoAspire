# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

- [ ] AC-1: Given <context>, when <action>, then <observable result>
- [ ] AC-2: ...
- [ ] AC-3: ...

## Non-functional
- [ ] Performance: <e.g. p95 under 200ms for endpoint X>
- [ ] Security: <e.g. no new unauthenticated surfaces>
- [ ] Accessibility: <e.g. WCAG AA for new UI>

## Out of scope (reminder)
- <Anything a reviewer might mistakenly expect — called out to prevent scope creep>
