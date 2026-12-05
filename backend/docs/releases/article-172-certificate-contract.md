# Article 172 certificate — owner-confirmed product contract

Status: owner-approved product rule amended 2026-12-05; durable issuance/number-entry implementation is not yet available.

## Decision (2026-11-27)

Moon generates the tax certificate from authoritative data. The user records only the exact letter number that already exists in the external system; Moon does not invent or sequence that number. This 2026-12-05 owner instruction supersedes the earlier wording below that assigned official issuance to an Emdad official. Company-registration approval remains separate from certificate processing. Do not show a generated certificate as an active official record until the authoritative data, durable record and artifact are actually connected.

If an approved notification is later connected, its CODE must use the exact user-entered external letter number, never Moon's tracking code or an invented value. Notification configuration and delivery are outside this amendment; do not send a notice before a durable record is committed.

## Existing implementation references

- src/features/company-panel/certificate-issued/index.tsx: existing printable certificate template and official logo layout; preserve design.
- src/features/company-panel/certificate-detail/index.tsx and certificates/index.tsx: company certificate views.
- src/panels/emdad/article172-approvals/: Emdad review screens.
- src/features/emdad-certificate-issuer-settings/index.tsx and src/shared/certificateIssuerSettings.ts: existing issuer settings UI, currently browser-local.
- backend/src/Moon.Platform.Api/Modules/Funding/PaymentModels.cs and FundingModels.cs: verified/reconciled payment and commitment models.

These screens currently contain static example certificate data and browser-local signer settings. They are not evidence of actual issuance. Replace sample data with authorized backend records before enabling live certificate views. No localStorage signature or bundled decorative stamp may be treated as an authorized official signature. Preserve template appearance, not sample content.

## Technical gates

1. Establish authoritative company identity, company-to-participation ownership and the actual eligibility evidence required for this certificate. Do not infer eligibility from company activation or a payment entry alone.
2. Generate the certificate from an authoritative, versioned data snapshot with the approved Moon template. Do not use sample data or browser-local signer settings.
3. Persist the exact external letter number entered by the user, linked to the generated certificate and its source snapshot. Validate presence/format only against an approved rule; never generate, rewrite or truncate the number.
4. Provide company-scoped access to the persisted certificate and its authorized print/download view; audit generation, number entry and reads. No cross-company access. Preserve prior versions and their source snapshots.
5. Notifications require a separately enabled, approved template and durable deduplicated delivery records. Do not claim delivery from provider acceptance.

No external API, credential, signature technology, tax eligibility criteria beyond already authoritative rules, or production release is assumed. The user-entered external number is the source of truth for that field. This document records the product rule, not production readiness. The current organization-panel section must remain explicit that number entry and certificate persistence are not yet connected.

## Draft template safety increment
The existing sample screens remain design references, not live certificate records. Operational certificate routes display an honest unavailable state until generation, durable number entry, access controls and artifact retrieval are connected. Preserve approved layout but do not expose sample values, fake numbers, or browser-local signer settings as real records. No generation or number-entry endpoint currently exists.
