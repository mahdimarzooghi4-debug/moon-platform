# Moon admin settings — internal users and public footer contact

This package extends the central Moon Settings workspace using existing approved identity and public-site contracts.

## Internal Moon users
- One manager action captures first name, family name and canonical mobile.
- The authenticated active `system_admin` is the approving authority for `InternalMoonUser`; the same command records definition and approval intent.
- The existing Keycloak disabled-account creation, exact named readback, exact `moon_internal_user` role assignment and independent activation verification are reused.
- Retries are bound to the same command ID and exact payload; changed payloads and duplicate mobile reservations conflict.
- Unified named internal-user creation carries that internal request ID as a Keycloak-side marker. If its create acknowledgement is uncertain, retry repeats the same idempotent create and reconciles only the unique disabled account carrying that exact marker; a pre-existing same-mobile account without the marker is never adopted. Legacy unnamed requests retain their existing one-shot provisioning behavior.
- Internal Moon users do not receive central per-operation delegation. DEC-0008 retires central Moon delegation as an authorization mechanism; no Aineh operation catalog or implicit permissions are copied.
- Existing app identity state and scoped admin controls remain authoritative.

## Public footer contact
- The canonical public footer reads phone, email, address and optional social links from `/api/v1/public/footer-contact`.
- Only an active central system administrator can read/update the persisted singleton through `/api/v1/admin/settings/footer-contact`.
- Updates are revision-checked and audited. Social URLs accept HTTPS only.
- The pre-existing security/notification switches remain browser-local presentation preferences only; they do not mutate server-side authentication, authorization, or notification policy.
- The migration seeds the exact phone, email and address already rendered in the current canonical footer; social URLs remain empty because no destinations were configured in the existing UI.
- The footer retains current values as a visual fallback if the public settings endpoint is temporarily unavailable.

PR remains Draft/Open. No Stage, QA admission, release approval, merge or Production deployment is performed by this package.
