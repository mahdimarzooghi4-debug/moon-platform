# Startup application rejection

## Scope

Adds a manager-authorized rejection decision to Aineh's initial startup-application review. Rejection is available only while an application is `pending_review`, before any Keycloak subject or startup organization has been provisioned.

## Contract

- `POST /api/v1/creative-house/startup-applications/{id}/reject`
- Requires the same current Aineh manager authority and acceptance boundary as startup approval.
- Requires `confirmReview=true`, a non-empty reason of at most 2,000 characters, and a non-empty command UUID.
- Locks the application row, records `Status=rejected` and `RejectionReason`, and appends `startup_application.rejected` audit evidence in one transaction.
- Retries of the exact command, actor, application, and reason return the original success. Reuse with changed content conflicts.
- `pending_activation` and `approved` applications cannot be rejected through this command. No Keycloak account, organization, membership, or startup data is deleted.
- Applicant tracking exposes the rejection reason only through the SMS-verified tracking flow (and existing legacy bearer tracking codes).

## Persistence

Migration `20261202135400_StartupApplicationRejection` adds nullable `moon.startup_applications.RejectionReason`. The downgrade refuses to drop recorded rejection reasons.

## Verification

PostgreSQL integration tests cover legacy and staged manager roles, unauthorized actors, missing confirmation/reason, reason bounds, idempotent replay, command reuse, and rejection refusal after activation has started. Browser regression covers the real review form and persisted status readback through mocked HTTP transport. Production acceptance and release approval remain separate.
