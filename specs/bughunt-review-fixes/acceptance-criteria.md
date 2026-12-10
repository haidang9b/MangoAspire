# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

The finding each AC covers is in parentheses; the IDs are defined in `spec.md`.

## Identity
- [ ] AC-1: (C1) Given an OpenIddict user who belongs to no role but has a stored `role: Admin` user claim, when a principal is built for a token, then it carries no `role` claim.
- [ ] AC-2: (C1) Given an OpenIddict user in the Customer role with a stored `role: Admin` user claim, when a principal is built for a token, then its only `role` claim is Customer.
- [ ] AC-3: (C1) Given a new OpenIddict registration or seed user, when the account is created, then no `role` user claim is stored.
- [ ] AC-4: (C1b) Given the Duende clients that receive refresh tokens, when an access token is refreshed, then its claims are rebuilt from the profile service (`UpdateAccessTokenClaimsOnRefresh` is true).
- [ ] AC-5: (C3) Given a Duende registration with a blank first or last name, when it is submitted, then the account is created without a 500, and `given_name` is the first name and `family_name` the last name.
- [ ] AC-6: (K1) Given either identity provider, when a user enters a wrong password 5 times, then the account is locked for 15 minutes and the login page says so.
- [ ] AC-7: (K2) Given either identity provider, when one client IP posts login or register more often than the limit, then it gets 429.
- [ ] AC-8: (K3) Given the base `appsettings.json` of either provider, then it holds no seed password; given a seed user with no password configured, when the seeder runs, then it skips that user with a warning.

## Messaging and saga
- [ ] AC-9: (A1) Given the broker is unreachable when the event bus first resolves its connection, when it becomes reachable, then the consumer retries, starts consuming and reports Healthy; while it waits it reports Degraded, not Failed.
- [ ] AC-10: (A1) Given the CDC stream consumer's setup fails with a transient error, when the cause clears, then it retries and starts consuming, and its state is visible to health checks.
- [ ] AC-11: (A2) Given a handler that fails with a transient database error and then succeeds, when the message is processed, then it is acked and not dead-lettered.
- [ ] AC-12: (A2) Given a handler that fails with a non-transient error, when the message is processed, then it is dead-lettered at once, as before.

## Shared infrastructure and commerce
- [ ] AC-13: (B2) Given `pageIndex = int.MaxValue`, when a query is paginated, then it returns an empty page instead of a negative offset.
- [ ] AC-14: (H2) Given a page size above 100, when a query is paginated, then at most 100 rows are returned.
- [ ] AC-15: (C2) Given an http identity authority in Development, when the JwtBearer options are resolved, then they resolve without the HTTPS-metadata error; outside Development HTTPS metadata stays required.
- [ ] AC-16: (H1) Given an unhandled exception outside Development, when the global handler writes the 500, then the body does not contain the exception message; in Development it still does.
- [ ] AC-17: (F6) Given a checkout request whose name, email, phone or other free-text field contains a control character or exceeds its column length, when it is validated, then it is rejected; a name with Vietnamese diacritics is accepted.
- [ ] AC-18: (H3) Given the AppHost's Grafana resource, then anonymous visitors get the Viewer role and cannot save dashboards or change data sources, users, alerting or settings.

## Chat agent
- [ ] AC-19: (D1) Given the plugins imported into a kernel as `AgentService` does, then every runtime function name is in `ToolCatalog`, and every write function is classified as a write.
- [ ] AC-20: (D1) Given the real `CartPlugin` invoked through the kernel with a quantity above the cap, when the tool authorization filter runs, then the cart API is never called.
- [ ] AC-21: (D2) Given grounding whose only matching digits are inside a product GUID, when a draft states that price or percentage, then the fact checker reports it as ungrounded.
- [ ] AC-22: (D3) Given a question the guards blocked, when the next allowed turn is sent, then the model does not receive the blocked text.
- [ ] AC-23: (D4) Given a document whose content changes while the backfill is embedding it, when the backfill saves, then the document stays queued for embedding.
- [ ] AC-24: (D5) Given a message or untrusted text containing Unicode Tag characters, then the format validator rejects the message and the untrusted-text filter strips them.

## Frontends
- [ ] AC-25: (E1) Given the cart or checkout page is opened, then the cart is reloaded from the server; given a checkout succeeds, then the cart in the navbar is cleared; given a remove or coupon change fails, then the cart is reloaded and an error is shown.
- [ ] AC-26: (E2) Given a shopper in any time zone, when the checkout page opens, then the pre-filled pickup time passes validation, and the API receives the pickup time as an ISO UTC instant.
- [ ] AC-27: (E3) Given a completed sign-in, when the user presses Back, then the browser does not return to `/callback`.
- [ ] AC-28: (E4) Given a Mango.Web session whose saved access token has expired, when the next request arrives, then the user is signed in again instead of getting 401s.
- [ ] AC-29: (E5) Given a Mango.Web checkout that the cart service refuses, then the checkout page still shows the cart and the service's reason.
- [ ] AC-30: (H5) Given any state-changing Mango.Web request, then it is a POST that requires a valid antiforgery token; Logout and cart-line Remove are no longer GETs.
- [ ] AC-31: (H6) Given Mango.Web's pipeline, then `UseAuthorization()` is called once.
- [ ] AC-32: (F10) Given a product description containing `&`, when Mango.Web shows it, then it reads `&`, and markup is still shown as text.
- [ ] AC-33: (F14) Given an admin edits a product in Mango.Web, when the save is sent, then it carries the product's `Version`, so a concurrent edit is refused.

## Non-functional
- [ ] Security: no new unauthenticated surface; no secret, card data or personal data added to logs.
- [ ] Build: no new compiler warnings in changed files; `dotnet test MangoAspire.sln` passes.

## Out of scope (reminder)
- B1 (exact stock shown to shoppers) and the other items under `spec.md` → Scope → Out.
