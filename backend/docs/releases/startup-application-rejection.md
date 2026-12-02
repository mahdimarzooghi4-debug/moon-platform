# Startup application rejection

The product owner approved seven single-choice reasons and SMS delivery through template 913751 (parameter reason). No free-text rejection is accepted. The initial review command accepts the exact stable code in the existing Reason field, stores the approved Persian label, and records the code and label in the audit. The server registry is authoritative; the seven options are fixed for this release, not editable through an admin CRUD workflow.

| Code | Manager label | SMS value |
|---|---|---|
| OUTSIDE_MISSION | فعالیت خارج از حوزه مأموریت آینه | خارج از مأموریت آینه |
| NO_PROTOTYPE | نداشتن محصول یا نمونه اولیه | نبود محصول یا نمونه اولیه |
| NO_TEAM | نداشتن تیم اجرایی مناسب | نداشتن تیم اجرایی مناسب |
| UNCLEAR_BUSINESS_MODEL | مشخص نبودن مدل کسب‌وکار | نامشخص بودن مدل کسب‌وکار |
| NO_INNOVATION | نداشتن جنبه نوآورانه | نداشتن جنبه نوآورانه |
| INSUFFICIENT_DOCUMENTS | ناکافی بودن مستندات | ناکافی بودن مستندات |
| DUPLICATE_APPLICATION | تکراری بودن درخواست | تکراری بودن درخواست |

Only the authorized Aineh manager may reject a pending_review application before activation. A row lock and command UUID preserve idempotency; the decision, audit and deduplicated StartupRegistrationSmsRejected outbox record commit atomically. No account or organization is deleted. SMS uses the existing registration dispatcher and registered mobile, with an empty outbox payload, fixed owner-supplied template, and one bounded parameter. No public tracking reason disclosure or new public page is part of this release. Existing public status lookup remains unchanged. No historical notification backfill.

The existing RegistrationNotificationsEnabled / SmsIr / API-key gate applies. Ambiguous sends require operator reconciliation, not automatic duplicate sending. Provider acceptance does not prove handset delivery. Actual template approval, exact parameter name, configuration and real delivery must be verified during authorized production acceptance; no real messages are sent by CI.

Persistence: additive RejectionReason migration, retained downgrade guard. Tests: manager authority, invalid/free-text reasons, audit/outbox atomicity and replay, all seven SMS labels, invalid source, browser dropdown and rejected status. Stage/production approval remains separate.
