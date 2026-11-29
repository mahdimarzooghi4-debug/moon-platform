# DEC-0009 — Contribution denomination

Owner-approved clarification of DEC-0008, 2026-11-29: new contribution amounts start at 10,000 toman and are multiples of 5,000 toman. Internal IRR minimum 100,000, increment 50,000. Enforce both together with the existing capacity, history, publication and official account gates. Do not round an entered contribution or silently admit a smaller final contribution. Remaining capacity below the minimum does not establish full funding.

The owner also states the aim that Moon's share received from startups is exact without rounding. DEC-0003 now specifies a 2–4% externally determined rate; the charging basis and rate precision remain unspecified. Denomination alone does not establish exactness for arbitrary rates or bases; do not invent a fee or deduction formula. Keep Moon revenue separate from organization-held project funds.

No approved rounding rule for proportional residual shares. The confirmed contribution minimum and increment do not automatically apply to refunds, corrections, organization payouts or transfers; applicability of the original general payment-multiple statement requires clarification for those flows. No automatic financial movement, real API activation, merge or deploy. FundingCapacityBoundary and focused tests implement contribution admission only; CI and final review pending.
