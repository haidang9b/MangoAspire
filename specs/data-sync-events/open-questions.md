# Open questions — Generic data sync through integration events

One `## OQ-n` block per `OQ-n` line in [spec.md](spec.md), written with the `analyze-open-questions`
skill. Keep a block after its question is decided; never renumber. Delete this file if the spec has no
open questions.

## OQ-1 — How should a consumer recover a product delete it missed, given that Products.API hard-deletes rows and a snapshot carries only products that still exist?

**Owner:** Dang Phan · **Outcome:** recommended · **Depends on:** none · **Status:** decided — Dang Phan (repo owner), 2026-12-10, Claude Code lead session: "B": soft-delete products in Products.API so snapshots carry tombstones
**Traced to:** AC-1, AC-8, AC-14, AC-15

### Problem statement
A consumer can miss a product's delete event, for example when it is dead-lettered or published
while that consumer's queue was unbound. The snapshot every consumer requests at start-up cannot
repair this, because the deleted row no longer exists in Products.API. We need to decide whether
that gap is acceptable or must be closed.

### Background & business context
- Fact: `DeleteProduct` removes the row (`src/Services/Products.API/Features/Products/DeleteProduct.cs`,
  `dbContext.Remove(product)`), so a snapshot built from the table cannot include it (design.md §4).
- Fact: ShoppingCart refuses only tombstoned products in `UpsertCart`
  (`src/Services/ShoppingCart.API/Features/Carts/UpsertCart.cs:62-64`). A product it never heard was
  deleted stays addable. Checkout then fails with "Products not found"
  (`ReserveProductStock.cs:97-103`), and the saga cancels the order.
- Fact: Debezium had the same gap for snapshots, but its retained stream also replayed deletes for 30
  days (`docs/CDC.md` → Replay).
- Goal: the copies in the cart and the chat match the catalog without manual repair.

### Business impact
- Users / UX: when the gap is hit, a shopper can add a deleted product and then sees the checkout
  fail, and the chat may still recommend it.
- Business process & revenue: one failed checkout per affected shopper, until someone fixes it.
- Technical & data: option B changes Products.API's data model; option A changes nothing.
- Operations & support: option A needs a documented manual fix.
- Compliance & risk: None.
- Downstream: Products.API (B only), `docs/PRODUCT_SYNC.md`, this spec's ACs.
- Cost of delay: none for the rest of the ticket. Only the delete path waits.

### Assumptions & constraints
- Assumption: missed deletes are rare. They need a handler failure on the delete event, or a delete
  during a broker-restart rebind. Confirm with Dang Phan if products are deleted often.
- Constraint: an event that carries partial state cannot be used to repair a delete (design.md §1).

### Available options
- **A — Accept and document:** keep hard deletes.
  - If the delete was dead-lettered, an operator moves it back from the dead-letter queue (the
    revision rule makes that safe).
  - If it was missed in a rebind window, the fix is to tombstone the row in the consumer by hand.
  - Pros: no extra code.
  - Cons: a manual repair, and the issue goes unnoticed until a checkout fails.
- **B — Soft-delete products in Products.API:**
  - `Product` gets `IsDeleted`, and a global query filter hides deleted rows from every existing
    read.
  - `DeleteProduct` sets the flag and bumps the revision instead of removing the row.
  - Snapshots include the tombstones (`IgnoreQueryFilters`).
  - Pros: every missed delete is repaired by the next consumer start, with no manual step.
  - Cons: a migration plus about eight queries that now rely on the filter, and deleted rows stay in
    the table. There is no unique index on product name, so recreating a product isn't blocked.
- **C — A "snapshot complete" event listing every live id:** consumers tombstone the rows that are
  not listed.
  - Pros: keeps hard deletes.
  - Cons: it races with a product created while the snapshot is in flight, which could tombstone a
    live product. It is the most complex option.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | Low: the gap stays | High: copies always heal | Medium: heals, but with a race |
| Development effort (lower is better) | Low: docs only | Medium: column, filter, delete slice, tests | High: new contract, race handling |
| Operational impact (lower is better) | Medium: manual repair | Low: none | Low: none |
| Risk (lower is better) | Medium: silent until checkout fails | Low: the filter is the one new rule | High: can hide live products |

Same for all: user experience when the gap is not hit (no change).

**Trade-off:** A wins on effort; B wins on business value, operations and risk. Risk decides: B
removes the manual repair at a modest one-off cost, and C's race makes it worse than both.

### PO recommendation & rationale
**Recommend B.** With a snapshot on every start, soft deletes make the copies heal themselves in
every case, which is what Debezium's replay gave us. The cost is one column, a query filter and a
changed delete slice in Products.API. Trade-off accepted: deleted products stay in Products' table.

### Risks & dependencies
- Raw SQL ignores the query filter; EF applies it to `ExecuteUpdateAsync`, so `ReleaseProductStock`
  updates 0 rows for a deleted product and logs it as missing, as today (design.md §6). Mitigation: a
  test that a deleted product is never returned, reserved or released.

### Stakeholder decision / confirmation
- **Decides:** Dang Phan (owner) · **Question:** for missed deletes, accept and document (A), or
  soft-delete products so snapshots repair them (B)? · **Needed by:** before implementation starts.
- **Until then:** everything except the delete path can proceed.

### Information gaps
- None.
