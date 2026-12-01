# PA-02 — Principal designation technical contract and minimum admission hardening

Status: proposed design, blocked for designation writes; not a new Business decision or implementation of effective principal authority.
Sources: DEC-0007, DEC-0004, DEC-0006, five-panel-aineh-principal-foundation.md, five-panel-oa-02a-review-admission.md. Reviewed candidate fdb82ea95325f58c75f176ef1258568848ca0182; main 11d387975e9085778f613ea55126fd0b88c43326.

## Approved authority
The principal Moon administrator designates the principal administrator of Aineh and each organization. Only Moon, Aineh and organization panels support scoped multi-user delegation; company and startup remain single-user. Central oversight is not approval, payout or official certificate authority. Principal designation is not a role. Preserve actual actor and historical identity, and never infer delegation for sensitive actions. Aineh alone has the project assignment/approval responsibility under DEC-0006/0004.

## Existing gap and bounded correction
The signed system_admin claim alone was enough to reach many routes in AdminAccessEndpoints and AdminManagementEndpoints, including legacy provisioning. An inactive or missing synchronized user could still reach those handlers with a previously valid role token. Apply a common per-request filter to those two groups: require authenticated signed system_admin, nonblank subject and currently active persisted user, with no-store and no handler invocation when denied. Preserve existing authorization policy and handler contracts. This minimum admission does not designate a principal or add a permission; it does not close the concurrent revocation-versus-mutation race after admission, does not revoke Keycloak tokens, and does not audit other independent admin groups. Generic provisioning, role retirement, delegation, and sensitive operation authorization remain separate review items. Regression exercises the filter against PostgreSQL including stale identity after deactivation in another context.

## Proposed designation evidence boundary
A future designation command must refer to a real, authorized appointing principal, target user, exact target context and membership (where applicable), explicit appointment evidence, recorded actor and decision time, and audit correlation. A record of an appointment is distinct from the current effective authority. No bootstrap from first user, sole active membership, system_admin token, name or seeded identifier. No external subject or mobile is guessed. Do not store passwords or token material in designation history.

Use immutable decision history and a derived current authority projection, not a mutable user flag. Link future replacement/revocation to the exact previous decision; preserve previous records. Exact state vocabulary, principal cardinality, permitted transitions and evidence source remain blocked. Do not implement designation storage with invented cardinality or an implied permanent authority.

## Operation admission and failure behavior (proposed)
- No verified bootstrap or designation: appointment and sensitive principal commands denied; do not infer absence of existing principal authority.
- Wrong role/context, inactive user/membership/context, conflicting or stale designation, or absent explicit sensitive-operation authority: deny with no mutation, audit grant, or external side effect.
- Recheck effective authority inside the future command transaction. Design a common locking/version mechanism for appointment, replacement/revocation and dependent decisions, with explicit ordering; don't treat HTTP admission as atomic authorization.
- Bind retry to actor, target, operation, exact prior decision/version and request digest; recheck access before any replay result. Audit accepted decision and durable effect in one transaction. Never resurrect old effective designation merely by toggling account status.
- No permission inheritance from principal label beyond approved catalog; separate legal signatory and financial/certificate rules. No new roles or cross-context grant.

## Product decisions required before PA-03
| Gate | Exact unresolved input |
|---|---|
| PA-B01 | Who identifies the initial Moon principal and what evidence/verification records that authority? |
| PA-B02 | Principal cardinality and scope, appointment initiation/acceptance timing and evidence, including any second authorization if explicitly required; none assumed |
| PA-B03 | Authorized replacement/revocation, effective timing, behavior during vacancy and historical account reconciliation |
| PA-B04 | Explicit delegable and nondelegable capability catalog including project assignment/approval, account changes and legally sensitive operations |
| PA-B05 | Session invalidation and race-safe revocation requirements, existing-user migration and invitation/activation contract |

## Backlog and admission
PA-01 read-only inventory is implemented; prior exact-head backend passed at observation. PA-02 technical design and minimum active-admin guard implemented; new CI pending. PA-03 durable designation record and resolver remains blocked PA-B01–03, PA-04 authorization/catalog and concurrency integration blocked PA-B04–05. OA-02b assignment still independently blocked by assignment timing and historical receipt assessment. No new principal/permission, write API, migration, auto-appointment, live account action, Stage, merge or Production deploy. Do not represent the technical proposal as an approved product policy.
