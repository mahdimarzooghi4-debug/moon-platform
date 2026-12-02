# Central Moon administration — owner-approved DEC-0008 amendment

Decision recorded 2026-11-30 in PR #348 comment 7289293315. Baseline 0e96bc1fee2b94768dc5d5a16e7f28e94df26610.

## Approved business change
For central Moon administration, the authenticated system_admin role replaces the independent owner-signed appointment and acceptance prerequisite. Preserve the existing account; no new account or grant is authorized by this decision. The independent owner key and central acceptance ceremony are no longer prerequisites. This amendment does not change Aineh or organization principal appointment/acceptance rules, startup/company isolation, financial policy, authentication or OTP security. Retain historical designation/audit records; do not fabricate an acceptance event or delete history.

## Implementation admission
- Central authorization: preserve authenticated exact subject, system_admin role, active matching application account, same-transaction enforcement and lock ordering. Do not equate role-only authorization with other panels' accepted-principal or delegated-authority checks. Preserve existing domain-specific checks.
- Review every central authority path, including ActiveMoonAdminFilter, ScopedCapabilityService, PrincipalDesignationCommands for non-Moon appointment transitions, PrincipalAppointmentEndpoints, finance boundaries, identity access/directory/dashboard, session fencing, and central delegation behavior. No synthetic acceptance or delegation actor event. Central delegation contracts that require an actual acceptance event must not be silently rewritten or fabricate evidence.
- Remove central acceptance UI as a prerequisite; retire central owner-command/acceptance production entry points consistently so they do not represent a second active authority model. Preserve other panel acceptance and OTP proof.
- Regression tests: existing active system_admin without appointment succeeds; missing role, unauthenticated, ambiguous subject, missing/inactive account denied; concurrent account deactivation and scope checks retained; organization/Aineh principal and delegation requirements unchanged; financial invariants intact. Review stale-session and historical revocation semantics explicitly before deployment.
- A new exact SHA requires full CI, Code Review, release bundle integrity, server-specific migration rehearsal or proof of unchanged migration inputs, explicit release admission and coordinated production verification. Previous bundle and approval are not evidence for changed binaries. Preserve automatic deployment guard.

Status: approved business amendment and implementation plan only. No runtime authorization change, production deployment, or account change in this document.
