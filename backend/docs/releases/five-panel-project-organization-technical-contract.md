# Technical design — project receiving-organization association and irreversible participation lock

Status: proposed Technical design and implementation backlog; not a new Business decision, not approved activation, not production admission.
Source: DEC-0004, DEC-0005, DEC-0006; cross-panel-business-integration.md; panel-capability-matrix-five-role-target.md. Reviewed integrated candidate 1a0ed88ddcb3d9aad8be91c2d1d1b60e52566561, main 11d387975e9085778f613ea55126fd0b88c43326.

## 1. Approved invariants (not proposed)
- Aineh manager alone selects exactly one registered receiving organization and approves publication. No separate acceptance/veto by Moon, startup or receiving organization.
- Project-owning startup and receiving organization are different concepts. The receiving organization is the party to direct receipts and direct stage payouts, subject to its verified official account and applicable legal authority.
- After first actual financial participation the assignment is immutable for all roles. Refund, reversal, stoppage and administrative action cannot unlock or redirect existing participation.
- No guessed mapping for historical projects, no automatic Emdad assignment, no financial success from browser state or payment callback alone. Public-site freeze.
- Publication requires the approved version and one assigned organization. Full verified reconciled funding attributable to that organization, Aineh explicit start authorization and date are separate from publication and payment.
- DEC-0006 leaves exact assignment timing, pre-participation reassignment, lock event, in-flight handling, historical reconciliation and transition prerequisites open.

## 2. Existing source and gap
Project.OrganizationId is the owner startup; ProjectVersion has immutable locked version evidence but no receiving organization association. Existing ProjectOrganizationReviewEndpoints.ReadAsync shows active supervisor/emdad candidates and four observed legacy-evidence booleans; AssignmentEnabled=false. These are neither verified official accounts nor a complete assessment of financial history. FundingCommitment records ProjectId and CommittedBySubject; FundingPayment references CommitmentId and provider details, not receiving organization, official account version or authoritative contributor organization. PaymentService.CreateIntentAsync persists the payment before calling the gateway and has no shared assignment lock. Legacy verified/reconciled states lack recipient attribution. Current gateway is disabled. New HTTP funding, execution, evaluation and publication commands are fail-closed; internal historical service code remains. Therefore no legacy event or absence of rows may be interpreted as a confirmed lock or permission to assign.

## 3. Proposed technical foundation (subject to technical review)
Use a distinct project receiving-organization aggregate, never overwrite Project.OrganizationId. Logical schema (names proposed, not runtime/API contract):
- Association: ProjectId (unique current association), RegisteredOrganizationId (real FK), AssociationVersion or immutable revision identity; provenance linking selecting actor and exact project/version reviewed, decision time and audit correlation. Current association cannot exist with two recipients. No synthetic default, unknown remains unassigned. Draft-stage nullability and permitted assignment transition remain gated.
- Association history: append-only immutable revisions with same project lineage, previous revision reference if a future approved reassignment permits it; preserve recorded recipient and version even if organization deactivates. No cascade deletion or historical rewriting. No write command or automatic backfill in foundation.
- Lock evidence: one irreversible fact tied to project and exact association revision and authoritative participation evidence identity; audit and persisted integrity; never derived from local clock alone, zero balance or UI. Evidence schema, producer and semantics depend on approved receipt and first-participation event contract. Unknown history is distinct from verified absence of participation. No provisional lock row that claims money received.
- Payment-attempt/receipt lineage: future authoritative attempt references exact association revision, organization, verified official account version, contributor identity and amount/currency. Store a durable pre-provider-call reservation/admission so process failure cannot allow reassignment while an external payment may still settle. Callback must correlate original attempt/recipient; verify and reconcile against authoritative direct receipt evidence. No external network call while holding a database lock across provider processing. External provider contract, cancellation and late delivery semantics must be defined before enabling.
- All operations affecting association, attempt admission, verified receipt/lock and publication serialize against the same project-scoped transactional guard (proposed PostgreSQL project row FOR UPDATE, fixed lock ordering). Row lock alone does not handle an external payment in flight: durable attempt state must prevent changes until authoritative resolution. Recheck authorization, current association/version, and evidence within the transaction. Use unique constraints, explicit stale conflicts, transactional audit/outbox where required. Replay must bind actor, project, exact revision and request digest and recheck scope before returning any private data. No client-generated proof or automatic grant.

## 4. Admission matrix (constraints; exact state names/commands not approved)
| Situation | Safe boundary |
|---|---|
| No recorded association, historical evidence unknown | No payment or publication; no inferred recipient; assignment write disabled pending history/transition contract |
| One valid association, no verified history assessment | Cannot infer permission to replace; no payment without official-account and contributor contract |
| Pending, ambiguous or in-flight payment | Block reassignment and fail closed; do not claim confirmed participation or clear the hold on local timeout |
| First authoritative participation evidenced | Persist irreversible lock against same association under common transactional guard; no operational override |
| Later refund, reversal or zero balance | Keep original assignment and lock, historical financial attribution intact |
| Organization inactive/unverified | No new operation requiring valid active recipient/official account; no automatic reassignment or deletion |
| Concurrent stale review or payment attempt | Reject stale mutation; never route funds against changed association |
| Project publication | Require one selected organization and approved exact complete version, Aineh authority; no organization veto; no new public behavior until release approval |

## 5. Explicit unresolved gates
A. Business/Technical: allowed first-assignment point; whether and under what conditions any reassignment before first participation is permitted. No assignment write enabled until fixed.
B. Authoritative lock trigger: actual receipt confirmation semantics, reference and proof of recipient, whether/how legacy participation is reconciled, authoritative distinction between no participation and unknown. Do not substitute commitment creation, callback, verified/reconciled legacy enum or a guessed timestamp.
C. Payment-attempt admission and terminal resolution, idempotency, late callback and provider uncertainty, validated official account ownership/version and historical retention.
D. Complete-plan/approval/publication transition, exact evidence and permissions including designated Aineh authority under DEC-0007; no inherited broad role permission. No change to public catalog.
E. Historical records: read-only inventory and explicit evidence-backed mapping or quarantine; no default association, deleting/rewriting history or unlocking. Production data not examined in this review.
F. Organization read visibility and certificate eligibility are independent; no association confers signing or financial authorization.

## 6. Ordered backlog
| Work package | Admission | Acceptance / dependency |
|---|---|---|
| OA-01 schema + read-only foundation | Proposed technical scope, ready for review | Separate aggregate, one current recipient constraint, FK, provenance, no automatic mapping or write API; safe historical unknown; migration and rollback reviewed; DB tests |
| OA-02 exact authorization and assignment transition | Blocked A,D,E | Explicit initial assignment contract; Aineh only; wrong-role, revoked, stale and duplicate attempts rejected; transactional audit |
| OA-03 official-account, contributor and receipt contract | Blocked B,C,E | Versioned receiving account evidence and immutable attempt/receipt lineage; no custody; no provider credentials or data guessed |
| OA-04 irreversible lock and concurrency | Blocked OA-02/OA-03 and B,C | Shared project guard, attempt reservation, authoritative first event, retries and late callback, refund cannot unlock, independent audit/event lineage |
| OA-05 publication and scoped views | Blocked OA-02/OA-04 and complete-plan/approval D | Approved locked version and selected recipient; no second approval; org sees only assigned projects; no public-site change without approval |
| OA-06 cross-panel QA / release | Blocked previous implementation | Negative role and race tests, migration preflight, real evidence contract tests, full integration CI, operator QA, explicit release authorization |

## 7. Required test cases before enabling writes
- Two simultaneous initial assignments: at most one current association; exact replay not second assignment; different input same idempotency key conflicts.
- No access for Moon admin, startup, company, receiving organization or revoked Aineh user; existing organization scopes do not grant other project access.
- Two overlapping assignment and payment admissions: one authoritative revision wins or request fails; no external payment for a stale recipient.
- Uncertain provider acknowledgement or delayed callback: block replacement while unresolved, preserve original receiving-account lineage. A late receipt cannot bind to a newer association.
- First confirmed participation commits lock and evidence atomically. Duplicate evidence does not duplicate lock or contribution. Reversal/refund does not remove lock; no role override or silent historical correction.
- Unknown legacy evidence cannot authorize assignment or publication; absence of row is not proof of no money. Existing public reads unchanged; no false success, fallback or zero.
- Database FK, uniqueness, append-only history, rollback atomicity, cross-project evidence rejection, organization deactivation and actual authorization race tests.

This is a design proposal and backlog decomposition. No runtime changes, migrations, payment activation, assignment command, new policy, or deployment. Existing fail-closed paths stay closed. The first implementable foundation must remain non-mutating to users until the missing transition/receipt/permission contracts are approved. Candidate QA is limited as recorded in five-panel-integrated-qa-admission.md. Exact-head CI for reviewed code still pending at design review; no release signoff.
