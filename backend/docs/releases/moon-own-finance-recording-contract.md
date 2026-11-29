# Moon own-finance recording — technical boundary v1

Status: technical foundation and proposed recording contract; not approval of undecided financial fields, evidence, accounting or authorization policies. Source: DEC-0003, DEC-0007, DEC-0008 and admin-organization-and-fund-business-design.md. Integrated baseline 430400fefb27e9fb23c5b1ac1485e1180d7ebe49 passed three workflows. No live transactions or Stage admission.

## Approved boundaries

Moon revenue has exactly three sources: Emdad in the pilot (retain actual organization identity for a future explicitly contracted organization), startup and income actually received by Moon from the fund. Moon alone supplies fund capital. Investments may be inside or outside Moon; external investments do not require a Moon project. Decisions and execution occur outside the system. Distinguish fund principal allocated, investment, return of principal, fund income and actual Moon revenue. Project-directed participation is a different domain, never automatically Moon capital or revenue. A fund contribution to a project uses ordinary company participation, not a fund command. Neither principal return nor gross fund income is automatically Moon revenue.

The startup share is externally determined before project registration, within the approved 2–4% range. Record actual receipts only after project funding and actual organization payment to startup, with authoritative linkage; the system neither calculates nor charges it. Charging base, installments and rounding remain undecided. Do not apply DEC-0009 contribution denominations to Moon revenue or investment records.

## Technical foundation in this slice

Internal classification vocabulary distinguishes the three Moon revenue categories, four fund history categories, and project participation. Classification accepts exact known codes only and provides no proof of a real transaction, eligibility, accounting recognition, permission, reconciliation, balance, or transfer. Not a persisted schema or public API. No automatic conversion between categories.

## Proposed technical contract for review before operational recording

- Separate the Moon revenue register and fund history from the existing project funding ledger. Reuse existing audit/identity infrastructure; do not route own-finance records through retired legacy payment, funding or ledger endpoints.
- Proposed minimum record envelope: immutable ID, typed category, actual source/counterparty reference, explicit amount and currency, actual event date, authoritative evidence reference, source transaction identity, recorded actor/time, and optional link to a genuine related record. Required fields, precise units, reference namespace and duplicate identity rules need confirmation; this envelope is not a migration.
- A trusted evidence adapter must verify the actual receipt/allocation/investment/return and its source; a browser field, user assertion, mock or uploaded image alone is not automatically verification. Evidence formats, verification authority and reconciliation criteria require approval.
- Bind authorization, evidence and persistence in one transactional command. Enforce scope, idempotency, duplicate-source protection and append-only audit; conflicting replay must fail. No generic finance permission or role-only grant. Existing project correction/settlement capabilities are not authorization for own-finance recording. Exact permission matrix and any separation of duties remain open.
- Proposed correction approach: preserve original, append linked correction with prior/new values, reason, evidence and actor; do not overwrite or delete. Correction authority, effective timing and approval rules remain unapproved. Do not copy project correction policy automatically.
- Fund investment references must support opportunities independent of Moon projects. Return of principal, fund income and actual income received by Moon require explicit evidence and lineage without automatic reclassification or double counting. No valuation, yield, realized profit, liquidity, fee, distribution or withdrawal formula.
- Display no records/unknown independently of a verified zero; do not derive cash or withdrawable balance from accounting sums. No totals across currencies without an approved conversion contract.

## Admission checklist for the next implementation slice

1. Confirm actual source identity, evidence types/verification and duplicate transaction key for each register.
2. Confirm record fields, amount units/precision and currency scope, correction rules and reconciliation semantics.
3. Confirm exact Moon permissions (read, record, correct, verify where applicable), delegation and authorized actor evidence. No grant implied by this document.
4. Confirm startup receipt linkage and fund income/return lineage, including cross-register deduplication.
5. Then implement persistence and migration, transactional commands, negative/concurrency tests, scoped API, live panel integration, CI and review.

Until these gates are satisfied, existing admin revenue and fund routes remain explicitly unavailable and the old fund-manager panel remains retired. No real posting, withdrawal, payment, investment execution, new role, production configuration, public-site change, merge or deploy.
