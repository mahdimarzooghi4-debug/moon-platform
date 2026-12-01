# Consolidated Moon development candidate

Source branches pinned for this candidate:
- PR #345: 2047de93781415b03cb6ea1c056b257b0331b078 (all three CI workflows successful).
- PR #347: ce6c1dfc7e119345587ef70f29881c053c4156d7 (backend and SMS login verified; remaining exact-head CI results must be checked before acceptance).
- Shared ancestor: a10e93d2d4117b44452e9332235755b912f365d9.

The tree starts from PR #347 and incorporates exactly four non-overlapping files from PR #345, including the residual-decision deadline guard and its tests. The four shared Keycloak/SMS changed files are byte-identical between the sources. No business policy is changed. Original PR branches remain Draft/Open and unchanged. This is a development candidate, not an accepted release.

## Moon release path

The owner confirmed that Moon has no separate Stage environment. Use disposable development/test infrastructure for integration and browser/operator QA. CI is not operational acceptance. No Stage admission or Stage deployment is required. The release chain is code review, exact-head green CI, comprehensive QA and debugging, explicit owner release approval, verified backup and recovery readiness, coordinated direct Production deployment, Production verification and monitoring. Preserve the existing coordinated SMS login deploy guard. No server contact, migration, account activation, image transfer, or deployment is authorized by this record. Main currently triggers a production deployment workflow; do not merge a candidate into main without explicit coordinated release authorization.

## Remaining gates

Complete actual scoped operation permissions across legacy routes, account lifecycle and external identity/owner trust configuration, exact approved project-plan terms, authoritative bank and notification evidence, project/report publication and financial settlement integration, and five-panel browser/operator acceptance. Existing test doubles and documentary financial records are not evidence of actual transfers or legal authority. Validate the production migration prerequisites using separately authorized read-only evidence. Confirm the exact candidate CI and review before release; no percentage of product completion is asserted.
