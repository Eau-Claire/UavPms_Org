# Release candidate — decision baseline

Recorded 2026-11-28 (UTC+7). Authority: user's Final Backend Stabilization prompt and subsequent Final Release Candidate addendum. A proposal is not approval; VERIFIED requires implementation/test evidence.

## Pinned local evidence

- Branch: `feat/rbac-region-scope`.
- HEAD: `4dd19a292e9dbf030c4ec9c362dc9149557c3325`.
- Master file: `docs/MASTER_SYSTEM_SPEC.md`.
- SHA-256: `5019872e839f8192893965b2874481a6e4872a6735b270ecd29d9245cc051a25`.
- Version inconsistency: heading still v2.0; introduction explicitly records v2.1 dated 2026-11-28. Pin bytes above rather than silently claiming a uniform v2.1 document.
- Working tree is dirty with Claude WIP and a staged test deletion; HEAD alone does not identify tested candidate bytes.
- Latest observed tests remain historical evidence from the preceding review, not new results for this addendum.
- Commitment, registration and Issue #171 have not been newly retrieved in this turn. Their approval provenance has not been independently verified.
- No `specs/BE-REQ-005*/spec.md` or acceptance.md exists locally. Production Tier-1 corrections require the baseline/test procedure, not an assumed freeze.

## Decisions

### Human freeze superseding the provisional table below

The subsequent HUMAN APPROVAL — FINAL RELEASE CANDIDATE DECISION FREEZE explicitly approves BD-01 through BD-15. Earlier PROPOSED/BLOCKED labels in the historical table below are superseded by that approval, not current pending decisions. BD-16 remains external coordination. Approved details: explicit Regions only (no child inheritance); assignment AND region for operational field roles; dispatch locks resources; postpone requires cancel/new mission for changes; deterministic Lead; Technician no asset CRUD; MF01 regional read for all roles; TowerId locked after review; Failed-only Retry; all Inspectors check in; trustworthy Admin assistance only; telemetry Analyst/Technician alone denied; nearest-target GPS including mid-span; isolated synthetic fixtures allowed; grouped commit/push/PR authorized after gates.

Human authorizes feature baseline ownership and narrowly scoped obsolete protected-test updates, preserving RED/lock/GREEN and independent review. No global unlock. No merge/deploy/production migration authority.

Correction to earlier audit: the AI MissionAccessPolicyTests path was NOT in locked-tests.txt at initial inspection; a combined command output had adjacent rg results. It is now explicitly locked after observed RED on 2026-11-28. BE-REQ-101 locked paths remain unchanged.

| ID | Status | Baseline / unresolved item |
|---|---|---|
| BD-01 | APPROVED | Pin actual Master revision/hash; preserve Commitment and registration. Resolve document conflicts explicitly. |
| BD-02 | PROPOSED | Operational assignment AND region; no hierarchy inheritance until approved. Assigned-only access remains explicit user direction; conjunction still pending. |
| BD-03 | PROPOSED | Lock roster/UAV/schedule/targets at dispatch; exact locking boundary awaits approval. |
| BD-04 | PROPOSED | Postponement before deadline; changes require cancel/new mission; conflicting transitions pending. |
| BD-05 | PROPOSED | BRL-09 first eligible Technician; tie-break AssignedAt ASC, Id ASC pending field verification/approval. No arbitrary reassignment. |
| BD-06 | APPROVED | Technician technical/BIST/FC only; general UAV CRUD Manager/Admin subject to scope/lifecycle. |
| BD-07 | BLOCKED | Preserve approved SRS regional read access if applicable; Master/FE handoff conflict must be resolved, not automatically narrowed. |
| BD-08 | PROPOSED | TowerId editable only Pending, locked after Approved/Rejected. |
| BD-09 | PROPOSED | Retry Failed/approved timeout state only, never active/success/finalized; actual timeout representation to inspect. |
| BD-10 | APPROVED | Each participant accepts; all assigned Inspectors check in; no mandatory Analyst/Technician GPS; no auto-check-in at start. |
| BD-11 | PROPOSED | Admin assistance preserves actual Inspector subject, acting admin, GPS/time/audit; cannot fabricate attendance. Exact API semantics unresolved. |
| BD-12 | PROPOSED | Telemetry Admin global, Manager region, Inspector region+assignment; Analyst/Technician alone denied. Conflicts with earlier BA Analyst telemetry read. |
| BD-13 | APPROVED | Nearest eligible target, sequence tie-break, nullable on missing/invalid GPS; no check-in radius reused. Mid-span exception remains BLOCKED until defined. |
| BD-14 | APPROVED | Preserve all 63 committed IDs; real evidence and protected-test procedure. Synthetic fixtures only where repository policy authorizes them. |
| BD-15 | APPROVED | Normal grouped commits, feature push and PR authorized after quality gates; no merge/deploy/force push/production migration/history rewrite. |
| BD-16 | BLOCKED | Defense/cutoff/test window and staging/hardware/AI environment not yet located; do not invent dates or URLs. |

## Release gates

Final target: RELEASE_CANDIDATE_VERIFIED. Backend-ready is an intermediate milestone. Current state: NOT_READY; RC-01 contains unresolved decisions and feature freeze gap. No release gate is VERIFIED by this record.

Explicitly approved BRL-05–10 instructions in the user prompt guide investigation, but do not silently overwrite frozen specs/protected tests. Confirmed nonconflicting implementation work still needs a concrete approved feature/test baseline under C-07.

## Required next approval

Human must approve or amend the PROPOSED rows, settle BD-07 and region inheritance, and authorize the baseline owner to establish BE-REQ-005 spec/Gate 5 plus the specific protected-test expectation changes. Routine commit/push/PR authority is already granted and need not be requested again.

Continue independent source retrieval, defect reproduction and evidence inventory while those decisions remain pending. Do not change proposal statuses to APPROVED without an explicit decision.
