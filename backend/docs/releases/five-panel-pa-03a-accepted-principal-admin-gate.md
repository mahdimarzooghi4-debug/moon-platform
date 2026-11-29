# PA-03a — Accepted Moon principal gate for legacy administration routes

## Scope

This slice replaces role-only admission on the legacy central administration surfaces with the accepted Moon principal lifecycle already recorded by PA-02 / DEC-0008.

Protected surfaces:
- `/api/v1/admin/*` through `AdminAccessEndpoints`
- `/api/v1/admin/management/*` through `AdminManagementEndpoints`
- `/api/v1/admin/dashboard`

The gate requires an authenticated active database identity, the existing Keycloak `system_admin` authentication role, and a currently accepted Moon principal designation. A Keycloak role alone is no longer sufficient.

## Revocation and transaction semantics

The filter starts a PostgreSQL READ COMMITTED transaction and calls the existing `ScopedCapabilityService` with the nondelegable `identity.subordinate_access.manage` operation. This is intentionally a principal-only admission check; it does not invent a delegated operation mapping for legacy endpoints.

The Moon principal advisory transaction lock remains held for the full endpoint execution. Appointment, replacement, and revocation use the same lock namespace, so a principal transition serializes with an already-admitted legacy admin request. After revocation commits, subsequent requests fail closed. READ COMMITTED is required here: a REPEATABLE READ snapshot acquired by the lock query before waiting could retain obsolete principal history even after a competing revocation commits. Read models invoked under the filter use the ambient READ COMMITTED transaction; their independent invocation retains REPEATABLE READ.

Existing handlers that opened their own transactions now reuse the ambient request transaction. Direct invocation outside the filter retains their original transaction behavior. The dashboard, Aineh inventory and project oversight read models preserve REPEATABLE READ when invoked independently.

## Explicit boundaries

- No Keycloak realm-role grant/revoke is performed by this slice.
- No owner public key, owner subject, designated mobile, or production trust configuration is supplied or activated.
- Pending appointment is not authority; only ACCEPTED is.
- Legacy routes are principal-only until each route has an approved operation-level capability mapping. Existing scoped panel endpoints continue to evaluate their exact capabilities.
- No broad delegation, automatic promotion, Stage, production release or deployment is authorized.

## Verification

PostgreSQL integration tests cover role-only denial, accepted-principal admission, lock/transaction continuity through the endpoint, post-revocation denial, a real blocked advisory-lock waiter that must see the committed revocation, and rejection when the Keycloak role is absent.

CI correction: restore the EF Core relational extension import and use the framework DefaultEndpointFilterInvocationContext instead of a custom test subclass. Exact-head CI pending. Full legacy route capability mapping, external account provisioning atomicity and operational owner configuration remain outside this correction.
