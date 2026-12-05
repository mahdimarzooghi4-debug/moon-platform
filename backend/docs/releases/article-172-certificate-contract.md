# Article 172 certificate — owner-confirmed product contract

Status: owner-approved product rule amended 2026-12-05; durable issuance/number-entry implementation is not yet available.

## Decision (2026-11-27)

The company requests its tax certificate in Moon. For the Emdad pilot, کمیته امداد issues it through the external process. The exact external letter number is recorded in Moon, and the issued certificate is then shown in the requesting company's panel. This latest 2026-12-05 owner clarification supersedes the same-day amendment below that described Moon as issuer. Moon must not create or sequence the external number. Company-registration approval remains separate from certificate processing. The exact mechanism for handing the issued artifact into Moon remains unspecified; do not show an issued certificate until the durable record and artifact are connected.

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
2. Provide company-scoped request creation and persist the request and its authoritative source data. Do not use sample data or browser-local signer settings.
3. Record the external issuance outcome and exact letter number; never generate, rewrite or truncate the number. Define the artifact handoff from the external process before implementation; do not assume API, upload, signer, or file format.
4. Provide company-scoped access to the issued certificate and its authorized view/download; audit request, issuance record, number entry and reads. No cross-company access. Preserve previous records and source snapshots.
5. Notifications require a separately enabled, approved template and durable deduplicated delivery records. Do not claim delivery from provider acceptance.

No external API, credential, signature technology, tax eligibility criteria beyond already authoritative rules, artifact handoff, or production release is assumed. The external letter number is the source of truth for that field. This document records the product rule, not production readiness. The company request, Emdad issuance record and company-panel display are not yet connected.

## Draft template safety increment
The existing sample screens remain design references, not live certificate records. Operational certificate routes display an honest unavailable state until company request, external issuance recording, durable number entry, access controls and artifact retrieval are connected. Preserve approved layout but do not expose sample values, fake numbers, or browser-local signer settings as real records. No request, issuance-record or number-entry endpoint currently exists.
