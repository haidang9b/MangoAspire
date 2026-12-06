# Open questions — Coupon limits and zero-total checkouts

One `## OQ-n` block per `OQ-n` line in [spec.md](spec.md), written with the `analyze-open-questions`
skill. Keep a block after its question is decided; never renumber. Delete this file if the spec has no
open questions.

## OQ-1 — Refuse a coupon whose discount is at least the subtotal, add a per-coupon minimum order, or both?

**Owner:** PO · **Outcome:** needs-decision · **Depends on:** none · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (C — both)

**Traced to:** AC-9, AC-10, AC-11

### Problem statement
Checkout must never publish a total of zero or less, and the backlog offers two ways to get there for
coupons. Which rule (or both) decides whether a coupon may be used on a given cart?

### Background & business context
- Fact: checkout floors the total at zero instead of refusing it (`ShoppingCart.API/Features/Carts/Checkout/CheckoutHandler.cs:63`).
- Fact: Payments requires a total above zero (`Payments.API/Features/ProcessPayment.cs:25`); a zero total dead-letters the command and strands the reserved stock (backlog section 8).
- Fact: coupons have no upper bound on the discount; the coupon-admin spec relied on the floor ("checkout already floors the order total at zero", `specs/coupon-admin/spec.md`).
- Goal: no free orders by accident, and a lever for promotions such as "$10 off orders over $50".

### Business impact
- Users / UX: a shopper with a coupon worth more than the cart is refused at checkout and told why.
- Business process & revenue: closes free orders; a minimum order protects margins on small baskets.
- Technical & data: one nullable column (`min_order_amount`); the rule runs where the use is counted.
- Operations & support: fewer stuck "Processing" orders to clean up by hand.
- Compliance & risk: pricing rule; none legal.
- Downstream: Coupons.API, ShoppingCart.API, SPA admin page, `docs/api/endpoints.md`.
- Cost of delay: the stock-draining bug stays open; Needed by: before implementation (this ticket).

### Assumptions & constraints
- Assumption: a coupon worth the whole basket is never intended (no "free gift" promotions) — confirm with PO.
- Constraint: Payments cannot take a zero total (`ProcessPayment.cs:25`).

### Available options
- **A — Refuse discount ≥ subtotal:** every coupon, existing ones included, needs a cart worth more than its discount. Pros: closes the bug with no admin action. Cons: no promotion lever.
- **B — Per-coupon minimum order only:** admins set a minimum per coupon. Pros: a real promotion lever. Cons: coupons without a minimum (all existing ones) can still zero a cart, so the bug stays open unless every coupon gets one.
- **C — Both:** A always applies; B is optional per coupon. Pros: bug closed for every coupon, plus the lever. Cons: one more field for admins.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | Medium: fixes the bug, no lever | Medium: lever, bug only fixed if configured | High: both |
| User experience | High: one clear refusal | Medium: zero-total orders still possible | High: clear refusal per rule |
| Risk / compliance (lower is better) | Low | High: bug open for unconfigured coupons | Low |
| Development effort (lower is better) | Low | Low | Low: one extra column and rule |

Same for all: Technical feasibility (High), Operational impact (Low).

**Trade-off:** A and C win on risk; B and C win on promotion value; risk decides it because B leaves the stock-draining bug open for every coupon an admin forgets to configure, so C.

### PO recommendation & rationale
**Recommend C — both.** The floor closes the bug for every coupon today, and the optional minimum gives
marketing the "orders over $X" promotion. Trade-off accepted: one more field on the coupon form.

### Risks & dependencies
- A minimum below the discount would make the floor refuse every order at the minimum — mitigation: the admin validator requires a minimum greater than the discount.

### Stakeholder decision / confirmation
- **Decides:** PO · **Question:** Adopt C (refuse discount ≥ subtotal for every coupon, plus an optional per-coupon minimum order)? · **Needed by:** start of implementation
- **Until then:** the Payments decline and the stock-handler fixes, which no answer changes.

### Information gaps
- None.

## OQ-2 — When is a coupon use counted (at checkout or when the saga succeeds), and how does a failed or compensated checkout give it back?

**Owner:** PO · **Outcome:** needs-decision · **Depends on:** none · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — count at checkout, give back when the order is cancelled)

**Traced to:** AC-5, AC-12, AC-13, AC-14, AC-15

### Problem statement
Use limits need a moment at which a use counts, and a rule for checkouts that fail afterwards. The
choice decides whether limits can be exceeded and whether a declined card burns a customer's coupon.

### Background & business context
- Fact: checkout is synchronous up to `CartCheckedOutEvent`; order, stock and payment then run asynchronously in the saga (`docs/CHECKOUT_SAGA.md`, Flow).
- Fact: every compensation path ends in Orders.API's `CancelOrder`, which publishes `OrderCancelledEvent` through its outbox; today nobody subscribes (`Orders.API/appsettings.json`, `UnroutableEvents`).
- Fact: ShoppingCart already calls Coupons.API at checkout, forwarding the shopper's token (`ShoppingCart.API/Extensions/IServiceCollectionExtensions.cs`, `AddAuthToken()`).
- Goal: limits that hold under concurrent checkouts, without punishing shoppers whose payment fails.

### Business impact
- Users / UX: decides whether a declined payment costs the shopper their single-use coupon.
- Business process & revenue: decides whether a "first 100 customers" coupon can be redeemed 110 times.
- Technical & data: a redemptions table in `coupondb`; Coupons.API joins the event bus for any give-back.
- Operations & support: give-back avoids "my coupon is used but I have no order" tickets.
- Compliance & risk: promotion budgets (pricing).
- Downstream: Coupons.API, ShoppingCart.API, Orders.API, `Mango.Events`, AppHost, `docs/CHECKOUT_SAGA.md`, `docs/EVENT_BUS.md`.
- Cost of delay: blocks the use limits (backlog item 3). Needed by: start of implementation.

### Assumptions & constraints
- Assumption: a limit exceeded by a few in-flight checkouts is not acceptable for capped promotions — confirm with PO.
- Constraint: Coupons.API must stay the owner of use tracking (backlog section 8, What we do 3).

### Available options
- **A — Count at checkout, give back when the order is cancelled:** Coupons.API counts the use atomically when ShoppingCart checks out; when the saga fails and the order is cancelled, Coupons.API hears `OrderCancelledEvent` and gives the use back. Pros: limits hold exactly; failed checkouts cost nothing. Cons: Coupons.API joins the event bus; a saga that never creates an order keeps its use until REL-SAGA-002 adds a broader failure signal.
- **B — Count when the saga succeeds:** checkout only checks uses already counted; Coupons.API counts on an order-completed event. Pros: nothing to give back. Cons: every checkout in flight passes the check, so caps and per-customer limits can be exceeded; needs a new completion event.
- **C — Count at checkout, never give back:** Pros: simplest, no event bus. Cons: a declined card or out-of-stock item burns the shopper's use for good.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | High: exact caps, fair to shoppers | Medium: caps leak under concurrency | Medium: exact caps, unfair to shoppers |
| User experience | High: failures cost nothing | High | Low: declined card burns the coupon |
| Technical feasibility | High: reuses the outbox event and processed-message store | Medium: needs a new completion event | High |
| Operational impact (lower is better) | Low | Medium: over-redemption to reconcile | High: support tickets for burnt coupons |
| Development effort (lower is better) | Medium | Medium | Low |

Same for all: Risk / compliance (Medium: all touch promotion budgets).

**Trade-off:** A wins on value, UX and operations; C wins on effort; B wins nothing outright. Business value decides it because the feature exists to enforce caps, which only A and C do, and C makes failed payments cost customers.

### PO recommendation & rationale
**Recommend A — count at checkout, give back when the order is cancelled.** It is the only option that
both holds a cap exactly and keeps a failed checkout free for the shopper. Trade-off accepted: a saga
that fails before creating an order keeps its use until REL-SAGA-002 adds a failure signal for it.

### Risks & dependencies
- A use counted for a checkout whose cart save then fails stays counted for that cart — mitigation: the redemption is keyed by cart, so retrying the cart reuses it.
- REL-SAGA-002 may restore a cart with the same id; a late give-back could then release the new checkout's use — mitigation: rare (needs a re-checkout before the cancellation arrives); it errs toward the shopper.

### Stakeholder decision / confirmation
- **Decides:** PO · **Question:** Adopt A (count at checkout, give back when the order is cancelled)? · **Needed by:** start of implementation
- **Until then:** the floor rule, the Payments decline, the stock-handler fixes.

### Information gaps
- None.

## OQ-3 — What does the per-user limit mean?

**Owner:** PO · **Outcome:** needs-decision · **Depends on:** OQ-2 · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — optional per-coupon limit per customer account)

**Traced to:** AC-16

### Problem statement
"Per-user use tracking" needs a definition: who is a user, how many uses each one gets, and whether
the number is fixed or set per coupon.

### Background & business context
- Fact: carts are keyed by the token's subject (`ClaimTypes.NameIdentifier`, `Mango.Infrastructure/Middlewares/CurrentUserContextMiddleware.cs`), the same under both identity providers.
- Fact: self-registration is open (`.agent/tickets/SEC-REGISTER-001/ticket.md`), so accounts are cheap.
- Goal: "one per customer" promotions, and unlimited coupons where that is wanted.

### Business impact
- Users / UX: a shopper over their limit is refused at checkout with a clear message.
- Business process & revenue: enables "once per customer" offers.
- Technical & data: one nullable column (`max_uses_per_user`); counts come from the redemptions table (OQ-2).
- Operations & support: None.
- Compliance & risk: pricing; an account-based limit is only as strong as registration.
- Downstream: Coupons.API, SPA admin page, `docs/api/endpoints.md`.
- Cost of delay: blocks the per-user limit. Needed by: start of implementation.

### Assumptions & constraints
- Assumption: limiting by account (not by email, card or address) is enough for now — confirm with PO.
- Constraint: only the account id is known to Coupons.API at checkout (spec, Identity).

### Available options
- **A — Optional per-coupon limit per account:** `MaxUsesPerUser` on each coupon; empty means unlimited; counts uses not given back. Pros: flexible, existing coupons unchanged. Cons: one more field.
- **B — Every coupon once per account:** Pros: nothing to configure. Cons: changes every existing coupon's behaviour; no multi-use coupons.
- **C — Limit by email or card:** Pros: harder to dodge with new accounts. Cons: the card never reaches Coupons (SEC-PCI-001); email is free text at checkout.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | High: both offer types | Medium: one offer type | Medium |
| User experience | High | Medium: surprising refusals on existing coupons | Medium |
| Technical feasibility | High | High | Low: card data is gone by design |
| Risk / compliance (lower is better) | Medium: cheap accounts | Medium | High: needs card or PII matching |

Same for all: Operational impact (Low), Development effort (Low).

**Trade-off:** A wins on value and UX; B wins only on configuration effort; C loses on feasibility. Business value decides it because the shop needs both "once per customer" and reusable coupons.

### PO recommendation & rationale
**Recommend A — an optional per-coupon limit per customer account.** It supports both offer types and
leaves existing coupons as they are. Trade-off accepted: a determined shopper can open more accounts
until SEC-REGISTER-001 or stronger identity checks land.

### Risks & dependencies
- Cheap accounts dodge the limit — mitigation: the total cap (`MaxUses`) still holds.

### Stakeholder decision / confirmation
- **Decides:** PO · **Question:** Adopt A (optional `MaxUsesPerUser` per coupon, counted per account)? · **Needed by:** start of implementation
- **Until then:** expiry, total cap and floor work.

### Information gaps
- None.

## OQ-4 — Does the `/admin/coupons` page get the new fields in this ticket?

**Owner:** PO · **Outcome:** recommended · **Depends on:** OQ-1, OQ-3 · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — yes, in this ticket)

**Traced to:** AC-17

### Problem statement
The API gains four coupon fields. Without the admin page, admins can only set them through Swagger
or curl.

### Background & business context
- Fact: `/admin/coupons` exists (COUPON-ADMIN-001) with a create/edit modal and EN + VI strings (`src/UI/mango-ui/src/pages/AdminCouponsPage/`).
- Fact: the page's form mirrors the API validators so mistakes are caught in the page's language (`CouponFormModal.tsx`).
- Goal: admins can use the limits the day they ship.

### Business impact
- Users / UX: admins configure limits without developer help.
- Business process & revenue: limits are usable at once.
- Technical & data: SPA types, form, table, two locale files.
- Operations & support: no hand-written API calls for admins.
- Compliance & risk: None.
- Downstream: SPA, `tests/e2e/tests/coupons.spec.ts`, `docs/frontend/*`.
- Cost of delay: limits exist but are unusable for admins.

### Assumptions & constraints
- Assumption: admins expect the edit form to show and keep the limits (an edit must not clear them) — confirm with PO.
- Constraint: no SPA test runner; lint, build and e2e only (`AGENTS.md`).

### Available options
- **A — Yes, in this ticket:** form fields, list columns, EN + VI. Pros: usable at once; the edit form sends the limits back, so an edit does not clear them. Cons: more surface in this ticket.
- **B — API only, page later:** Pros: smaller ticket. Cons: the edit form would send only the discount and clear the limits on every edit.

### Evaluation matrix
| Criterion | A | B |
|---|---|---|
| Business value | High: usable at once | Low: Swagger only |
| User experience | High | Low: an edit clears the limits |
| Development effort (lower is better) | Medium | Low |

Same for all: Technical feasibility (High), Operational impact (Low), Risk / compliance (Low).

**Trade-off:** A wins on value and UX; B wins on effort; UX decides it because with B the existing edit form silently clears the new limits.

### PO recommendation & rationale
**Recommend A — yes, in this ticket.** The limits only matter if admins can set them, and the current
form would clear them on every edit. Trade-off accepted: a larger ticket.

### Risks & dependencies
- Depends on OQ-1 (minimum order) and OQ-3 (per-user limit) for which fields exist.

### Stakeholder decision / confirmation
- **Decides:** PO · **Question:** Ship the new fields on `/admin/coupons` (EN + VI) in this ticket? · **Needed by:** Step 2
- **Until then:** backend work.

### Information gaps
- None.

## OQ-5 — Is the Products stock-reservation input (follow-up 3) in scope?

**Owner:** PO · **Outcome:** recommended · **Depends on:** none · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — in scope, with the matching release fix)

**Traced to:** AC-18

### Problem statement
The backlog asks that every saga-step handler answer bad input with a failure event. The stock
reservation handler still throws on a repeated product id and validates the item list, so the saga
never hears back.

### Background & business context
- Fact: `ReserveProductStock` builds `ToDictionary` over the items, so a repeated product id throws; its validator rejects an empty list (`Products.API/Features/Products/ReserveProductStock.cs`); follow-up 3 in the backlog.
- Fact: repeated product ids can reach it from real carts: concurrent adds of one product can create duplicate cart lines (backlog follow-up 2).
- Fact: `ReleaseProductStock` has the same `ToDictionary`; once reservation copes with repeats, a failed payment would send a release that throws and strands the stock (`ReleaseProductStock.cs`).
- Goal: "no checkout path can leave reserved stock behind" (backlog section 8, Done when).

### Business impact
- Users / UX: a checkout with a duplicate line completes or fails cleanly instead of hanging.
- Business process & revenue: no stuck orders, no stranded stock.
- Technical & data: two handlers in Products.API; no schema change.
- Operations & support: fewer dead-lettered messages.
- Compliance & risk: None.
- Downstream: Products.API, `docs/CHECKOUT_SAGA.md`.
- Cost of delay: the saga can still hang at stock reservation.

### Assumptions & constraints
- Constraint: a reservation without a `CorrelationId` cannot be answered and still fails validation.

### Available options
- **A — In scope, with the release fix:** sum repeated product ids in reserve and release; decline non-positive quantities and an empty list with `StockReservationFailedEvent`. Pros: closes every known dead-letter path in the saga. Cons: touches Products.API in this ticket.
- **B — Separate ticket:** Pros: smaller diff. Cons: the "no stranded stock" goal is not met.

### Evaluation matrix
| Criterion | A | B |
|---|---|---|
| Business value | High: meets Done when | Low |
| Risk / compliance (lower is better) | Low | Medium: stuck sagas remain |
| Development effort (lower is better) | Low: two small handler changes | Low |

Same for all: Technical feasibility (High), User experience (Medium), Operational impact (Low).

**Trade-off:** A wins on value and risk; effort is a wash; value decides it because the ticket's Done when names every checkout path.

### PO recommendation & rationale
**Recommend A — in scope, with the matching release fix.** It is small, follows the same "answer, don't
throw" rule as Payments, and the release fix is needed once reservation accepts repeats. Trade-off
accepted: Products.API is touched in a coupon ticket.

### Risks & dependencies
- `ReleaseProductStock` uses `ExecuteUpdate`, which EF InMemory cannot run — mitigation: unit-test the summing on its own; the e2e suite covers the release.

### Stakeholder decision / confirmation
- **Decides:** PO · **Question:** Include the Products reservation/release input fixes in this ticket? · **Needed by:** Step 2
- **Until then:** everything else.

### Information gaps
- None.

## OQ-6 — What do we do about the guessable seeded codes?

**Owner:** security lead · **Outcome:** needs-decision · **Depends on:** OQ-3 · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (B — keep them, one use per customer)

**Traced to:** AC-19

### Problem statement
`10OFF`, `20OFF`, `30OFF` and `40OFF` are seeded by `HasData` in every environment and follow an obvious
pattern. Do we disable, limit or keep them?

### Background & business context
- Fact: the four codes are seeded in `Coupons.API/Data/EntityTypeConfigurations/CouponConfiguration.cs` and flagged as guessable in backlog section 8, Evidence.
- Fact: the Playwright suite creates its own `E2E…` coupons and does not use the seeded ones (`tests/e2e/support/api.ts`).
- Fact: every worktree shares one dev database (lead's brief, 2026-12-05), so a data migration here reaches the other branches' manual testing.
- Goal: a demo that works out of the box without a free-money code in production.

### Business impact
- Users / UX: demo users can still try a coupon.
- Business process & revenue: limits what a guessed code can cost.
- Technical & data: an `UpdateData` on four rows, or none.
- Operations & support: an ops note for real deployments.
- Compliance & risk: security (guessable discount codes).
- Downstream: Coupons.API migration, `docs/api/endpoints.md`.
- Cost of delay: a guessed code works unlimited times per account.

### Assumptions & constraints
- Assumption: this repo is a demo/learning shop and has no production deployment yet — confirm with security lead.
- Constraint: no breaking data change on the shared dev database (lead's brief).

### Available options
- **A — Deactivate the seeds:** Pros: no guessable code is live. Cons: the demo needs an admin to create a coupon first; other branches lose the codes in manual testing.
- **B — Keep them, one use per customer:** the seed sets `MaxUsesPerUser = 1`; with the floor (OQ-1) a guessed code saves one account at most $40 on an order above $40. Pros: demo still works; shared DB unaffected for other branches. Cons: guessable codes stay live; new accounts get a new use.
- **C — Leave them as they are, document:** Pros: no change. Cons: unlimited uses per account.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | Low: demo needs setup | High: demo works | High |
| Risk / compliance (lower is better) | Low | Medium: one use per account | High: unlimited |
| Operational impact (lower is better) | Medium: affects other branches' data | Low | Low |

Same for all: Technical feasibility (High), Development effort (Low), User experience (Medium).

**Trade-off:** A wins on risk; B and C win on demo value; C loses on risk. Risk decides between B and C, and the shared database plus the demo goal decide between A and B, so B.

### PO recommendation & rationale
**Recommend B — keep the seeds, one use per customer**, and document that a real deployment
deactivates them on `/admin/coupons`. Trade-off accepted: the codes stay guessable, but each account
gets one use and the floor stops them from zeroing an order.

### Risks & dependencies
- Open self-registration multiplies the one use — mitigation: SEC-REGISTER-001; admins can deactivate the codes at any time.

### Stakeholder decision / confirmation
- **Decides:** security lead (with PO) · **Question:** Keep the seeded codes with one use per customer, and deactivate them in real deployments? · **Needed by:** Step 2
- **Authority:** the user is the repo owner of this solo project and gave a blanket decision; the lead raises these security calls for explicit confirmation in the final report.
- **Until then:** everything except the seed migration.

### Information gaps
- None.
