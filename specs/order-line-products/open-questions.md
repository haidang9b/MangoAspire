# Open questions — Order lines show the products that were bought

One `## OQ-n` block per `OQ-n` line in [spec.md](spec.md), written with the `analyze-open-questions`
skill. Keep a block after its question is decided; never renumber. Delete this file if the spec has no
open questions.

## OQ-1 — What should an order line stored without product details show, in the API and in both clients?

**Owner:** lead (acting PO) · **Outcome:** recommended · **Depends on:** none · **Status:** decided — the lead, 2026-12-06, BUG-ORDER-001 brief, under the user's request to fix this bug ("Decide for yourself. At every choice, pick the best option, record it … Never ask the user"; the brief prefers returning `null` with a translated SPA placeholder): adopt the recommendation (C — `null` from the API; a placeholder name and no line total in both clients). Confirmed by the lead at the Step 1 approval, 2026-12-06 (approved by the lead; the user asked for this bug to be fixed on 2026-12-06).
**Traced to:** AC-6, AC-9, AC-10

### Problem statement
The fix fills new lines, but 102 existing lines, and any checkout in flight while services are
deployed, have no name and a price of 0. We must decide what the API returns for them and what the
SPA and Mango.Web show, without a hard-coded English word in the SPA.

### Background & business context
- Fact: `GetOrderById` returns `d.ProductName ?? "Unknown"` and `Price = d.Price`
  (`src/Services/Orders.API/Features/Orders/GetOrderById.cs:42-43`).
- Fact: all 102 `order_details` rows in the dev `orderdb` have `product_name IS NULL` and
  `price = 0` (the lead, 2026-12-06).
- Fact: the SPA renders the name as is and the line total as `$${(item.price * item.count).toFixed(2)}`
  (`src/UI/mango-ui/src/pages/OrderDetailsPage/OrderDetailsPage.tsx:78,81`). Everything the SPA
  writes for a user goes through `t()`, EN + VI (`docs/frontend/i18n.md`, section 4).
- Fact: Mango.Web binds `ProductName` as `string` and shows the unit price and subtotal with
  `{0:c}` (`src/UI/Mango.Web/Models/OrderDto.cs:30-37`, `Views/Order/Details.cshtml:160-166`). It has
  no localisation.
- Fact: the API writes `null` properties; no `DefaultIgnoreCondition` is configured (searched
  `src/Shared`, `Orders.API`, `Mango.Gateway`).
- Goal: customers never see a wrong product name or a wrong amount, in either language.

### Business impact
- Users / UX: what customers see on every order placed before the fix.
- Business process & revenue: None; the order totals are right either way.
- Technical & data: the `OrderItemDto.productName` contract (nullable or not) in both clients.
- Operations & support: a $0.00 line invites "why was this free?" questions.
- Compliance & risk: None.
- Downstream: SPA `types/order.ts`, `OrderDetailsPage`, both locales; Mango.Web `OrderDto.cs` and
  `Details.cshtml`; `docs/api/endpoints.md`.
- Cost of delay: the read path and both clients cannot be written.

### Assumptions & constraints
- Assumption: no other client reads `GET /api/orders/{id}` — confirm with the lead (searched: only
  the SPA's `ordersApi.ts` and Mango.Web's `IOrdersApi.cs`).
- Constraint: the SPA shows no hard-coded English text (SPA-DEBT-001, `docs/frontend/i18n.md`).
- Constraint: a line has no name exactly when it was stored without the snapshot, because the name
  and the price are written together from the same event line.

### Available options
- **A — Keep "Unknown" from the API:** no client change. Pros: nothing to do. Cons: English in the
  Vietnamese SPA; $0.00 line totals stay.
- **B — `null` from the API; a translated placeholder name; the line total still $0.00:** Pros:
  fixes the i18n defect with one key. Cons: $0.00 still misstates what the customer paid.
- **C — `null` from the API; a placeholder name and "N/A" instead of the line total, in both
  clients:** the SPA translates both; Mango.Web, English-only, shows the English text. Pros: nothing
  wrong is shown; a missing name is visibly "unknown". Cons: a few more lines in each client.
- **D — Return a nullable price too:** `price: null` for such lines. Pros: the contract says
  "unknown" for the price as well. Cons: breaks Mango.Web's `decimal Price` binding (System.Text.Json
  refuses `null` for a non-nullable `decimal`), so it widens the change for no visible gain over C.

### Evaluation matrix
| Criterion | A | B | C | D |
|---|---|---|---|---|
| User experience | Low: English in VI, $0.00 | Medium: translated, still $0.00 | High: translated, nothing wrong shown | High: same as C |
| Technical feasibility | High: nothing to do | High | High | Medium: contract change in both clients |
| Development effort (lower is better) | Low | Low | Low | Medium |
| Risk / compliance (lower is better) | Medium: wrong amounts shown | Medium: wrong amounts shown | Low | Medium: Mango.Web binding break |

Same for all: Business value (Medium: only orders placed before the fix are affected).

**Trade-off:** A and B win on effort; C and D win on user experience; C wins over D on risk and
effort. User experience decides it: the point of the bug is that customers see wrong data.

### PO recommendation & rationale
**Recommend C.** Customers see either the real product and price or an honest "details
unavailable", never "Unknown" or $0.00, in both languages and in both clients. Trade-off accepted:
the clients infer "price unknown" from a missing name rather than from the price itself.

### Risks & dependencies
- A client added later must handle `productName: null` — mitigation: the nullable type in
  `OrderDtos.cs` and `types/order.ts`, and a note in `docs/api/endpoints.md`.

### Stakeholder decision / confirmation
- **Decides:** the lead (acting PO, under the user's request to fix this bug) · **Question:** Return
  `null` and show a placeholder name with no line total in both clients? · **Needed by:** Step 1
  approval.
- **Until then:** the event, ShoppingCart, saga and Orders write-path changes, which no answer here
  would undo.

### Information gaps
- None.

## OQ-2 — Should the order lines already stored without product details be backfilled?

**Owner:** lead (acting PO) · **Outcome:** recommended · **Depends on:** none · **Status:** decided — the lead, 2026-12-06, BUG-ORDER-001 brief ("leave them, which seems acceptable for dev data, given the placeholder above … don't add a migration that reaches another service's database"; "Decide for yourself"): adopt the recommendation (A — leave them; they show the OQ-1 placeholder). Confirmed by the lead at the Step 1 approval, 2026-12-06 (approved by the lead; the user asked for this bug to be fixed on 2026-12-06).
**Traced to:** no AC: nothing changes for these rows; AC-6 and AC-9 cover how they read.

### Problem statement
The 102 existing lines have no name or price. We must decide whether to fill them in, and from
where, given that Orders cannot read the products database.

### Background & business context
- Fact: all 102 `order_details` rows in the dev `orderdb` lack a name and a price (the lead,
  2026-12-06).
- Fact: Orders has no access to `productdb`, and no migration may reach another service's database
  (the lead's brief; `AGENTS.md`, no cross-slice calls).
- Fact: the saga's `ContextData` holds the same event, so it has no names either
  (`CheckoutSagaOrchestrator.cs:61`).

### Business impact
- Users / UX: past orders show "Product details unavailable" instead of their products.
- Business process & revenue: None; totals are right.
- Technical & data: a backfill would need data Orders does not own.
- Operations & support: None for dev data.
- Compliance & risk: None.
- Downstream: None.
- Cost of delay: None; this ticket can ship without it.

### Assumptions & constraints
- Assumption: the affected orders are dev data only, with no production orders to repair — confirm
  with the lead.
- Constraint: no cross-service database access (`AGENTS.md`).

### Available options
- **A — Leave them:** past lines keep the placeholder. Pros: no boundary crossed, nothing to run.
  Cons: those orders stay incomplete.
- **B — One-off script joining `orderdb` with `productdb`:** fill the name and today's price. Pros:
  names come back. Cons: crosses service boundaries, and today's price is not the price paid, so the
  "repair" would write wrong amounts.
- **C — Enrich at read time from Products.API:** Orders calls Products for lines without a name.
  Pros: names show. Cons: a new runtime dependency on the read path and the same wrong-price
  problem, for dev data.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | Low: past dev orders stay incomplete | Medium: names back, wrong prices | Medium: names back, wrong prices |
| Technical feasibility | High | Low: crosses database boundaries | Medium: new service call |
| Development effort (lower is better) | Low | Medium | Medium |
| Risk / compliance (lower is better) | Low | High: wrong amounts, boundary breach | Medium: coupling, wrong amounts |

**Trade-off:** B and C win only on showing names; A wins on feasibility, effort and risk. Data
correctness decides it: neither B nor C can recover the price that was paid.

### PO recommendation & rationale
**Recommend A.** The data that was lost cannot be recovered correctly inside the service
boundaries, and the affected orders are dev data that now read as "details unavailable" rather than
wrong. Trade-off accepted: those orders stay incomplete.

### Risks & dependencies
- If production ever had such orders, the same reasoning applies; the placeholder covers them.

### Stakeholder decision / confirmation
- **Decides:** the lead (acting PO, under the user's request to fix this bug) · **Question:** Leave
  the existing lines as they are? · **Needed by:** Step 1 approval.
- **Until then:** everything; no answer changes the code in this ticket.

### Information gaps
- None.

## OQ-3 — Should an order line also carry the product's image?

**Owner:** lead (acting PO) · **Outcome:** recommended · **Depends on:** none · **Status:** decided — the lead, 2026-12-06, BUG-ORDER-001 brief ("Decide; keep the change minimal unless there's a clear reason"; "Decide for yourself"): adopt the recommendation (A — no image on order lines). Confirmed by the lead at the Step 1 approval, 2026-12-06 (approved by the lead; the user asked for this bug to be fixed on 2026-12-06).
**Traced to:** no AC: the decision keeps the image out of scope.

### Problem statement
The replicated product also has an `ImageUrl`. We must decide whether order lines should snapshot
and show it as well, in this ticket.

### Background & business context
- Fact: ShoppingCart's replica has `ImageUrl` (`src/Services/ShoppingCart.API/Entities/Product.cs`).
- Fact: `order_details` has no image column (`OrdersDbContextModelSnapshot.cs`), and neither order
  details page has an image slot (`OrderDetailsPage.tsx`, `Details.cshtml`).
- Fact: the bug report is about the name and the price only (the lead's brief).

### Business impact
- Users / UX: a thumbnail would make lines easier to scan; nobody has asked for one.
- Business process & revenue: None.
- Technical & data: an image needs an event field, a new column and an Orders migration.
- Operations & support: None.
- Compliance & risk: None.
- Downstream: Orders migrations, where BUG-TRACE-001 is adding one in parallel.
- Cost of delay: None.

### Assumptions & constraints
- Constraint: keep the change minimal (`AGENTS.md`, the lead's brief).

### Available options
- **A — No image:** fix the name and price only. Pros: minimal, no migration. Cons: no thumbnails.
- **B — Snapshot and show the image:** an event field, an `image_url` column and a migration, and
  UI in both clients. Pros: richer order page. Cons: a feature nobody asked for, and a migration
  next to BUG-TRACE-001's.

### Evaluation matrix
| Criterion | A | B |
|---|---|---|
| Business value | Medium: fixes the reported defect | Medium: a nice-to-have on top |
| Development effort (lower is better) | Low | High: migration and UI in two clients |
| Risk / compliance (lower is better) | Low | Medium: migration conflict with BUG-TRACE-001 |

Same for all: Technical feasibility (High).

**Trade-off:** B wins only on page richness; A wins on effort and risk. Scope decides it: this is a
bug fix, and B is a feature.

### PO recommendation & rationale
**Recommend A.** Fix what is broken; an image on order lines can be its own feature request.
Trade-off accepted: order lines have no thumbnail.

### Risks & dependencies
- None.

### Stakeholder decision / confirmation
- **Decides:** the lead (acting PO, under the user's request to fix this bug) · **Question:** Leave
  the product image out of order lines? · **Needed by:** Step 1 approval.
- **Until then:** everything; no answer changes the code in this ticket.

### Information gaps
- None.
