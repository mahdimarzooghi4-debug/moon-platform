# DEC-0006 — Project organization assignment authority

> Subsequent owner-approved decisions: [DEC-0008](DEC-0008-five-panel-business-contract-closure.md) governs where it supersedes this historical decision, including previously unresolved questions. Consult it before implementing any lifecycle or authority rule.

Status: Business decision explicitly approved by the product owner on 2026-11-28.
Related: [DEC-0002](DEC-0002-national-csr-pilot-and-five-role-model.md), [DEC-0004](DEC-0004-approval-and-certificate-authority.md), [DEC-0005](DEC-0005-project-funding-and-disbursement-responsibility.md), [Five-panel capability matrix](panel-capability-matrix-five-role-target.md).
Scope: authority to determine the organization associated with a project, not implementation.

## Approved decision

The manager of the single creative house Aineh (مدیر خانه خلاق آینه), not the startup, determines the organization associated with a project. This is part of the project review and assignment business boundary. The startup defines and submits its project; Aineh determines the relevant organization and approves the project under DEC-0004. The associated organization is the relevant party for project funding and direct disbursement under DEC-0005. Official tax certificate issuance remains subject to the organization's actual legal authority.

Moon administration defines and registers organizations. Aineh has authority only to select the relevant organization from those already registered by Moon; it has no authority to define or register organizations. This clarification does not grant any project approval or veto to Moon or the selected organization.

Each project is associated with exactly one organization, selected by Aineh. Multiple concurrent organization associations for a single project are not permitted. A registered organization may be associated with multiple projects. This is the required target association cardinality; the draft-stage requirement and exact assignment timing remain to be specified. The authoritative association must reference a registered organization; the organization's tag derives from that association. Funding receipt, direct disbursement and any legally authorized certificate issuance must remain attributable to the relevant organization under DEC-0004 and DEC-0005. Emdad remains the pilot organization. No hard-coded assignment or silent historical data remapping is authorized. Organizations do not gain access to unrelated projects; enforce scope in Backend.
Each project is associated with exactly one organization, selected by Aineh. Multiple concurrent organization associations for a single project are not permitted. A registered organization may be associated with multiple projects. This is the required target association cardinality; the draft-stage requirement and exact assignment timing remain to be specified. The authoritative association must reference a registered organization; the organization's tag derives from that association. Funding receipt, direct disbursement and any legally authorized certificate issuance must remain attributable to the relevant organization under DEC-0004 and DEC-0005. Emdad remains the pilot organization. No hard-coded assignment or silent historical data remapping is authorized. Organizations do not gain access to unrelated projects; enforce scope in Backend. The public project cards, details, and participation summary display the name of the assigned receiving organization.

## Approved organization lock after first financial participation

Once the first financial participation in a project has occurred, its assigned organization cannot be changed. This applies to every operational role, including Aineh and Moon administration. The rule protects continuity of the receiving organization, external disbursements, payment history and tax certificates. No reassignment, administrative override, refund-based unlock or silent remapping of historical financial records is authorized after the lock. The lock takes effect upon creation of the first persisted funding commitment in the backend, including a commitment awaiting payment. Assignment and commitment creation serialize on the same project row. The organization must be known before funds can be directed to its official account under DEC-0005.

## Approved project publication authority

Aineh alone determines the associated organization and approves the project for publication. Once Aineh has approved the project and assigned its one registered organization, publication does not require a separate acceptance, review, approval or veto by that organization or Moon administration. The organization has no additional project-approval step. Its funding receipt, direct disbursement and legally authorized certificate issuance responsibilities remain unchanged. Publication must preserve the existing authoritative approved-version and access controls; the exact publication transition and operational prerequisites are to be specified in Technical. This is a Business decision only and does not authorize changing the live public site.

## Still undecided

Historical projects with participation records and no recorded organization require a separately reviewed historical mapping. Do not infer permission to redirect project funds or transfer historical payment/certificate ownership. No new roles, automatic approvals, production activation, migration, or runtime changes.

This record resolves the assignment-authority, single-organization cardinality, post-participation lock and publication-approval questions in the earlier capability matrix and decisions, not the remaining association lifecycle questions.
