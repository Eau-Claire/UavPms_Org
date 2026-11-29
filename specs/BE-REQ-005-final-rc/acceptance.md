# BE-REQ-005 — Frozen Gate 5 acceptance baseline

Approved by Human Owner on 2026-11-28 through the explicit Human Approval freeze. Recorded by independent baseline owner. **FROZEN requirements/test scenarios; NOT_RUN execution status.** No RED/GREEN pass is asserted by creating this file. Developer AC IDs are not invented replacements for the 63 committed functional cases.

## 1. First slice: AI policy and SQL visibility

| ID | Requirement | Given / When / Then | Evidence layer | Status |
|---|---|---|---|---|
| AC-AI01 | FR-001 | Admin with no scope/assignment reads any operational mission; allowed. Lifecycle action guards remain separate. | Policy + authenticated API | NOT_RUN |
| AC-AI02 | FR-001 | Manager explicitly granted region A reads another creator's A mission; allowed; B/null-region denied; creator without A grant denied. | Policy, PostgreSQL list/detail, API/JWT | NOT_RUN |
| AC-AI03 | FR-001 | Parent grant alone reads child-region mission; denied. Explicit child grant allows otherwise eligible access. | PostgreSQL + API/JWT | NOT_RUN |
| AC-AI04 | FR-001/002 | Inspector/Analyst/Technician has matching active assignment AND explicit mission-region grant; view allowed. Either condition missing, inactive/replaced/cancelled assignment or mismatched current account/assignment role; denied. | Parameterized policy + API/JWT | NOT_RUN |
| AC-AI05 | FR-002 | Analyst granted region but not assigned attempts view/review/upload/retry; all denied. Assigned Inspector cannot review; Technician cannot upload/review. | Policy + API/JWT | NOT_RUN |
| AC-AI06 | FR-002 | Manager+Analyst views regional mission through Manager; review/retry requires Analyst assignment and region. Assigned eligible Analyst upload on Completed mission remains allowed. | Policy + API/JWT | NOT_RUN |
| AC-AI07 | FR-003 | Mission in B references tower in A; Manager A list and detail both deny; nullable TowerId neither grants nor removes otherwise valid mission access. | Actual PostgreSQL query translation + API | NOT_RUN |
| AC-AI08 | FR-003 | Same caller/list/detail across assigned, unassigned, wrong-region, creator-only and multi-role cases; returned IDs equal authorized set, no URL/metadata leak. | PostgreSQL repository + API/JWT | NOT_RUN |
| AC-AI09 | FR-004 | Remove explicit grant, active assignment or qualifying role; next request denied; another role's legitimate permission still works. | API/JWT + authoritative state | NOT_RUN |
| AC-AI10 | HC-01/03 | Missing/invalid JWT ->401; authenticated unauthorized ->403 per envelope, without mutation or protected media response. | Real in-process ASP.NET/JWT | NOT_RUN |

Existing `MissionAccessPolicyTests` uses mocked caller/EF InMemory: useful supplemental policy regression, **not** SQL/API acceptance evidence. Historical expectations regional Analyst review/upload/list and inherited child region are superseded by BD-02; authorized RED changes must invert those expectations and add positive matching assignment+scope and multi-role cases. Record exact test names/diffs and run RED before production change; retain path locking. Existing protected unrelated test files remain untouched.

## 2. Remaining release acceptance roadmap

| ID | Requirement | Required cases | Status |
|---|---|---|---|
| AC-DATA01 | FR-005 | Same bytes across mission/users/standalone never reuse foreign URL/run/event; same-mission dedup, concurrent upload uniqueness; standalone approval creates no operational ticket/alert/report/statistics. | NOT_RUN |
| AC-MISSION01 | FR-006 | Draft edits allowed; after dispatch roster/UAV/schedule/targets immutable in every locked state; postpone reason/time/deadline; cancel releases bookings; new assessment required. | NOT_RUN |
| AC-GPS01 | FR-007/008 | Individual acceptance and multiple Inspectors; missing/partial/nonfinite/invalid GPS, missing target/geometry, reversed sequence; 49/50/51m and configured radius; one missing Inspector keeps Confirmed; concurrent last check-in produces valid Ready once. | NOT_RUN |
| AC-START01 | FR-008 | Confirmed start denied; Ready authorized Inspector/Admin succeeds once; no generated check-in/ActualStart overwrite; expired consumed assessment denied; completed mission downstream MF04 still works. | NOT_RUN |
| AC-ADMIN01 | FR-007 | Assisted attendance has real Inspector subject, actor, verified GPS/audit; unsupported trustworthy flow disclosed, no absent Inspector bypass. | NOT_RUN |
| AC-TEL01 | FR-009 | REST, JoinMission, JoinDrone and delivery share approved telemetry matrix; inventory read cannot subscribe; actual connection stops after scope/assignment/role/account revocation. RAM latest state only, duplicate/stale/offline/reconnect/restart; real hardware latency/offline measured separately. | NOT_RUN |
| AC-ASSET01 | FR-010 | Technician general UAV CRUD denied but authorized BIST/FC works; regional field roles MF01 read-only, wrong-region denied; Manager/Admin manage. | NOT_RUN |
| AC-AI11 | FR-011/012 | Reject reason, immutable review/reviewer/time/tower; healthy-only zero-defect confirmation immutable/no ticket; nearest-target tie-break/mid-span/NULL; failed/timeout retry only, concurrent retry and stale callbacks safe. | NOT_RUN |
| AC-MAINT01 | FR-013/014 | One ticket/anomaly under concurrent approval; deterministic eligible Lead; Open fallback; explicit ticket reassignment; Technician execute/Manager verify; both valid photo types, positive materials, rework reason; closure resolves anomaly. | NOT_RUN |
| AC-REPORT01 | FR-015 | Correct notification recipients, persistence and milestone dedup; terminal reminder exclusion; operational report counts/standalone exclusion; frozen Snapshot/detail/authorized exports consistent. | NOT_RUN |
| AC-RC01 | HC-01..05 | Actual PostgreSQL transaction/concurrency constraints; Release build/full applicable tests; external integration/staging/NFR, eight demos, 63 original case accounting and independent acceptance. | NOT_RUN |

## 3. Execution rules and commands

1. Establish RED tests mapped to rows before production edits. Use `SDD_PHASE=RED` for explicitly authorized expectation corrections only; preserve original expectation/BD/reason and stronger coverage in audit. Lock the exact files before returning to CODE. No global unlock or Skip-for-green.
2. Run focused project suites while iterating. Slice A command: `dotnet test Services/AIInspectionService/UavPms.AIInspectionService.Tests/UavPms.AIInspectionService.Tests.csproj --filter FullyQualifiedName~MissionAccessPolicyTests`. Add actual new API/PostgreSQL test filters after locating reusable existing harness; do not invent a nonexistent project path.
3. Record commit+dirty file identity, command/runtime/provider/environment, test totals, failures/skips/blocked and evidence. An unavailable integration is BLOCKED, never PASSED. Policy mocks do not satisfy AC-AI07/08/10.
4. Independent Judge checks the mapped slice after GREEN. One final `dotnet build UavPms.sln -c Release` and applicable Release tests at whole-release close; two final verification passes after last substantive correction. Do not repeatedly run full build during policy edits.
5. Preserve original 63-case IDs and NFR/Commitment scope. Actual mapping/catalogue and real staging/hardware/AI/independent outcomes remain required. No tests have been executed by the baseline owner.
