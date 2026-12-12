# II. Testing Documentation

Project: UAV Power-line Maintenance System (UAV-PMS)  
Document baseline: 26 October 2026; repository revision inspected: `aa7f10b`.  
Status: test strategy and execution plan, supported by existing test source code. No test suite was executed while preparing this document. Existing README results are historical claims, not verified results for this baseline.

This chapter follows [Report 2 — Project Management Plan](../report2/GFA26SE66_Report2_Project_Management_Plan.docx.md) and [Report 3 — Software Requirements Specification](../report3/GFA26SE66_Report3_Software_Requirements_Specification_v0.4.md). Feature freeze is planned for 15 November 2026, release freeze for 27 November, and internal completion for 30 November. Dates and proposed quality gates below describe planned work, not completed milestones.

## 1. Scope of Testing

Testing evaluates whether UAV-PMS correctly supports authorized users through common functions and the four main workflows, preserves data integrity, and handles invalid requests and integration failures. The backend in this repository is the directly inspected target. Frontend behavior, real AI inference and physical UAV operation require their corresponding applications or equipment; they remain planned cross-system validation activities.

| Scope | Features and functions to be tested | Existing test basis / remaining scope |
| --- | --- | --- |
| Common functions | Login, OTP, token refresh, password reset, user/profile management, role and geographic access; regions, substations, lines, towers and assets; settings, audit logs and reports | Identity and Operations .NET tests; Python suites; Playwright API specs. Complete UI and cross-role journeys remain planned. |
| MF01 — Pre-mission readiness | Inspection scope, personnel availability, UAV technical inspection, site feasibility, readiness result, validity and expiry | Operations assessment, technical-inspection and feasibility tests; `api-test/tests/test_pre_mission.py`. Validate database-backed conflicts and real GIS boundaries separately. |
| MF02 — Mission planning and dispatch | Create from a valid assessment, scheduling, resource booking, assignment response, dispatch notifications, cancellation, suspension, resumption and reassignment | Mission lifecycle, booking, priority, assignment and authorization tests. Complete deployed role/state matrix remains planned. |
| MF03 — Field execution | Check-in, target confirmation, UAV handover, start/complete guards, telemetry, incidents, emergency alerts and flight logs | Operations field-execution, MQTT, alert and flight-log tests. Simulator and controlled hardware validation remain distinct planned activities. |
| MF04 — Analysis and maintenance | Media validation, analysis submission/status/retry, callback validation, detection review, severity evaluation, maintenance evidence and report export | AIInspection, InspectionEvaluation and Operations tests; Python media/maintenance suites. Real-model accuracy and complete UI acceptance require separate evidence. |
| Cross-service integration | Gateway routing, PostgreSQL/PostGIS persistence, Redis OTP/session behavior, RabbitMQ delivery, gRPC evaluation, MQTT and SignalR notifications | HTTP/gRPC suites and service tests exist. Mocked publisher/consumer tests do not establish broker delivery, reconnect or deployed-system behavior. |
| Non-functional behavior | Authorization, data confidentiality, input/file validation, consistency under concurrent updates, recovery, response time, browser usability and compatibility | Selected negative and concurrency tests exist. Workload-based performance, browser compatibility and recovery qualification are planned. |

Excluded from this chapter's software acceptance claim: production-scale availability certification, penetration-test certification, regulatory flight approval, electrical-grid safety certification, exhaustive autopilot/firmware validation, and correctness of third-party platforms. AI training experiments and detector benchmarking are owned by the research workstream; this chapter requires versioned evaluation evidence and checks the application's integration with the selected model. Simulated flights and mock AI callbacks cannot substitute for physical-flight or model-quality evidence.

Unit/component testing is owned by the relevant developer during implementation, using isolated inputs, mocks and in-memory stores. Integration testing is jointly owned by the backend and AI integration owners once compatible service builds and fixtures are available. System testing follows feature freeze and exercises deployed MF01–MF04 flows. Acceptance testing is coordinated by the project leader with representative role users and the supervisor/reviewer when available. Section 2.2 defines inputs, timing and exit criteria for each level.

Constraints and assumptions:

- Use an isolated, migrated test database and non-production accounts for SystemAdmin, Manager, Inspector, Analyst and Technician. API role names must follow the implementation even where the SRS uses a descriptive role title.
- Database seed fixtures require explicit opt-in (`ALLOW_API_TEST_DB_SEED=true`) and a disposable PostgreSQL/PostGIS database. Record the data version and cleanup procedure before execution.
- EF Core InMemory does not reproduce PostgreSQL transactions, spatial behavior or database locking. These require real-database integration tests.
- External email delivery, GPU availability, camera/UAV equipment, weather and connectivity may constrain execution. Report affected cases as Blocked or Not Run; do not infer Pass from a substitute.
- Existing Python runners and Playwright configuration must be reviewed for target URLs, credentials, test-data writes and legacy route assumptions before execution. The current Playwright configuration points to a hosted domain and is API-only.
- Historical README counts can drift from source code. Test-file counts, test-method counts and parameterized executed-case counts are different measures and must not be combined.
- The referenced `Report5_Unit Test.xls` and `Report5_Test Report.xls` templates were not found in the inspected repository. Section 4 supplies a Markdown case register for later transfer; it does not claim conformance to unavailable workbook columns.
- Numeric performance/load targets and a formal browser support matrix must be baselined before their acceptance runs. Until then, measurements are exploratory and cannot prove an NFR passed.

## 2. Test Strategy

Testing is risk-based: prioritize access control, mission readiness/state transitions, resource conflicts, telemetry identity, evidence retention, AI callback integrity and confirmed-defect maintenance. Reuse existing suites, reconcile their assertions with the current SRS, and add missing scenarios to the execution backlog. Test every important workflow with valid, invalid, boundary and unauthorized inputs. After a fix, rerun the failing case and affected regression suites.

### 2.1 Testing Types

The completion criteria below are proposed release gates, aligned with Report 2's requirement that P0/P1 scenarios pass and no Severity 1/2 defect remain.

| Testing type | Objective | Technique | Completion criteria |
| --- | --- | --- | --- |
| Functional and business-rule | Verify CF and MF01–MF04 behavior | Equivalence partitions, boundary values, decision tables, state-transition tests and positive/negative journeys | All selected P0/P1 cases pass; expected state, persisted records and side effects match the requirement. |
| Authorization and input security | Prevent unauthorized actions, geographic data exposure and invalid payload/file processing | Role × action × ownership/scope matrix; missing/expired token; malformed identifiers, upload types and callback values | Required negative cases reject access/input without unauthorized persistence or information exposure; no unresolved Severity 1/2 finding. |
| Integration and data integrity | Verify contracts and durable cross-service effects | HTTP/gRPC contract checks; real PostgreSQL/PostGIS fixtures; message correlation; duplicate/out-of-order input; storage and audit verification | Required service interactions succeed with correct identifiers and data; duplicates do not create unintended business effects; failures are observable. |
| Concurrency and recovery | Prevent invalid mission/resource states and recover from dependency failures | Competing booking/state requests; broker or worker interruption in an isolated environment; bounded retry, reconnect and replay | No conflicting reservation or invalid terminal state; no lost committed evidence; recovery meets the agreed scenario criteria. |
| Performance | Characterize API, telemetry and analysis-job behavior under representative load | Fixed dataset and workload; measure p50/p95 response time, throughput, errors and resource use; separate AI inference from queue/transport time | Reviewed workload and numeric targets are recorded before the qualifying run and met by the measured results. Existing microbenchmarks alone do not satisfy this gate. |
| Usability and compatibility | Verify role users can complete tasks and interpret failures | Manual browser walkthroughs, form/error checks, GIS and report inspection; keyboard and viewport checks | All selected role tasks complete on the baselined browser/viewport matrix without blocking UI defects. |
| Regression and smoke | Detect changes that break an established build | Health/auth smoke first, then affected automated suites and complete release regression | Smoke succeeds; all required regression cases pass; skipped/blocked cases are reviewed explicitly. |
| AI integration and evaluation | Separate correct application handling from useful model output | Fixed callback fixtures including empty detections, malformed confidence/boxes and repeat results; real-worker runs on versioned media; research-owned held-out evaluation | Integration cases pass; actual model identity and dataset version are recorded; agreed model metrics and limitations are reviewed independently of callback tests. |

Priority: P0 covers access-control failures, evidence/data loss and invalid critical mission execution; P1 covers core MF01–MF04 completion; P2 covers less critical alternate and presentation cases. Severity 1 means a critical security/data-integrity failure or total core-flow outage; Severity 2 means a major core-flow failure without a reasonable workaround. Lower-severity issues require an owner, disposition and documented release decision.

### 2.2 Test Levels

`X` means the type is planned at that level; it does not mean execution has completed. A project named `*.Tests` may contain both unit and component-integration tests. Likewise, a test named “EndToEnd” using in-memory dependencies is not evidence of a deployed system test.

| Type of Tests / Test Level | Unit / Component | Integration | System | Acceptance |
| --- | :---: | :---: | :---: | :---: |
| Functional and business-rule | X | X | X | X |
| Authorization and input security | X | X | X | X |
| Integration and data integrity | — | X | X | — |
| Concurrency and recovery | X | X | X | — |
| Performance | — | X | X | — |
| Usability and compatibility | — | — | X | X |
| Regression and smoke | X | X | X | — |
| AI integration and evaluation | X | X | X | X |

| Level | In charge | Inputs and timing | Focus and acceptance criteria |
| --- | --- | --- | --- |
| Unit / Component | Nguyễn Nhật An; Phạm Hoàng Minh Châu for AI-related logic | Current code, business rules and deterministic fixtures; throughout development through 15/11 and after fixes | Validators, handlers, calculations and state guards. Required tests pass before merge; reviewer checks meaningful assertions. Report coverage if collected, without inventing a coverage threshold. |
| Integration | Nguyễn Nhật An with Phạm Hoàng Minh Châu; Trần Ánh Quốc supports telemetry | Compatible service builds, migrated test database, broker/cache, contract fixtures; through feature freeze and 16–20/11 | Actual protocol, persistence and asynchronous boundaries; required contracts and database-backed invariants pass with traceable logs. |
| System | Nguyễn Nhật An and Phạm Hoàng Minh Châu; Nguyễn Quốc Khánh reviews | Integrated frontend/backend/worker build, role accounts, seeded GIS assets and simulator; 16–26/11 | Complete MF01–MF04, regression and agreed NFR scenarios. All P0/P1 pass; no open Severity 1/2 defects; blocked cases disclosed. |
| Acceptance | Nguyễn Quốc Khánh coordinates representative users and supervisor/reviewer | Stable release candidate, accepted system report, role scripts and known limitations; 28–30/11 | Role users demonstrate core workflows and review evidence. Record acceptance decision, reviewer, date and any accepted limitations. |

### 2.3 Supporting Tools

Versions below come from repository manifests, not a claim that every tool is installed or that tests have run.

| Purpose | Tool | Vendor/In-house | Version |
| --- | --- | --- | --- |
| .NET test execution | xUnit; Microsoft.NET.Test.Sdk; Visual Studio adapter | xUnit.net / Microsoft | 2.9.2; 17.12.0; 2.8.2 |
| Assertions and mocking | FluentAssertions; Moq | Community / open source | 6.10.0; 4.20.72 |
| Isolated persistence | EF Core InMemory | Microsoft | 9.0.16 in applicable test projects |
| Coverage collection | coverlet.collector | Coverlet project | 6.0.2 |
| HTTP regression | pytest; HTTPX | Open source | 8.4.1; 0.28.1 in `api-test/requirements.txt` |
| Test dashboard/history | FastAPI; Uvicorn; SQLite-backed runner | Open source + in-house `api-test` | 0.116.1; 0.35.0; runner versioned by Git revision |
| API contract/regression checks | Playwright APIRequestContext | Microsoft | Declared `@playwright/test` range `^1.49.1`; record lockfile resolution for execution |
| Legacy service suites | Python HTTP/gRPC runners | In-house + Requests/grpcio dependencies | Repository revision; install per-suite requirements and record resolved versions |
| Telemetry and AI fixtures | MQTT drone simulator; mock AI worker | In-house | Repository revision; see [simulator](../../mqtt-drone-simulator.md) and [mock worker](../../mock-ai-worker.md) |
| Defect and execution evidence | Git revision, TRX, JUnit XML, HTML report, case register | Git / framework reporters / in-house | Per-run artifacts; planned formal Report 5 workbook export |

## 3. Test Plan

### 3.1 Human Resources

Assignments follow Report 2. Detailed test responsibilities below operationalize that allocation; they do not claim that members have already completed the activities.

| Worker/Doer | Role | Specific Responsibilities/Comments |
| --- | --- | --- |
| Nguyễn Quốc Khánh — SE193464 | Project leader, requirements and acceptance reviewer | Maintain requirement-to-case mapping, coordinate frontend/manual scenarios, review defects and execution evidence, manage milestone and release/acceptance decisions. |
| Nguyễn Nhật An — SE193338 | Backend and integration test owner | Maintain .NET/API tests, prepare database and role fixtures, validate gateway/broker/cache/GIS contracts, reproduce and fix backend defects, retain execution artifacts. |
| Phạm Hoàng Minh Châu — SE193418 | AI and evaluation test owner; system testing | Test analysis requests/callbacks, scoring and model integration; maintain versioned AI evaluation evidence; execute cross-service MF04 and regression with backend owner. |
| Trần Ánh Quốc — SE181995 | UAV, camera and telemetry validation owner | Prepare simulator and bench fixtures, check camera/telemetry identity and interruption cases, perform controlled hardware/flight validation and supply logs; support system tests. |
| Representative role users and supervisor/reviewer — participants to be confirmed | Acceptance participants | Walk through agreed role scenarios, review outputs and limitations, and record acceptance feedback. Participation is planned rather than assumed completed. |

### 3.2 Test Environment

| Purpose | Tool | Provider | Version |
| --- | --- | --- | --- |
| Backend build/runtime | .NET SDK and ASP.NET Core | Microsoft | `global.json`: 9.0.100 with `latestFeature`; test projects target net9.0; local SDK observed 9.0.121 |
| Isolated service deployment | Docker Engine and Compose | Docker | Exact installed versions and image digests to be recorded per run |
| Relational/spatial integration | PostgreSQL with PostGIS | PostgreSQL / PostGIS projects | External database; exact server/extension versions and migration revision to be recorded |
| OTP/cache and asynchronous messaging | Redis; RabbitMQ; Eclipse Mosquitto | Respective open-source projects | Compose tags: `redis:alpine`, `rabbitmq:3-management-alpine`, `eclipse-mosquitto:2`; resolve mutable tags to digests per run |
| API regression service | Python container and `api-test` | Python / project team | `python:3.12-slim`; pinned dependencies in requirements file |
| Playwright API suite | Node.js/npm and Playwright | OpenJS / Microsoft | Node/npm versions to be recorded; use committed package lock |
| Browser system/acceptance testing | Frontend build and agreed desktop/mobile viewport matrix | Project team / browser vendors | Frontend commit and exact browser versions to be baselined before system testing |
| Email and file evidence | Test mailbox/provider credentials; isolated upload/report storage | Configured provider / project team | Configuration identifier and storage location per run; secrets excluded from reports |
| UAV and telemetry | Simulator, Raspberry Pi/camera and available UAV/flight controller | Project team / hardware vendors | Hardware IDs, firmware, simulator commit and connection settings per run |
| Actual inference | Versioned AI worker and model; CPU/GPU host | Project AI workstream | Worker commit, checkpoint hash, class schema, runtime and dataset version per run |
| Test host resources | Development/staging machine and network | Project team | Record OS, CPU, RAM, GPU if used, storage and network; no hardware capacity baseline is asserted here |

Prepare a small deterministic hierarchy of regions → substations → lines → towers → assets, users with distinct geographic scopes, eligible/ineligible UAVs, overlapping/non-overlapping bookings, expired/current assessments, valid/invalid images and known detection outputs. Use a unique run identifier for generated data. Keep UTC timestamps in execution artifacts and record the display timezone. Restore or clean test fixtures after each destructive scenario.

Entry criteria: test target and build are identified; required services are healthy; migrations and fixtures are applied; accounts and external dependencies are available; expected outcomes are reviewed. If an entry criterion fails, record the run/case as Blocked with the cause. Never count an unexecuted case as passed.

### 3.3 Test Milestones

Dates are planned in day/month/year format and align with Report 2. Earlier development activity is not retrospectively certified by this document.

| Milestone Task | Start Date | End Date |
| --- | --- | --- |
| Reconcile existing suites, SRS traceability, test data and Report 5 case inventory | 26/10/2026 | 31/10/2026 |
| Maintain unit/component tests and close MF01–MF04 integration gaps | 26/10/2026 | 15/11/2026 |
| Baseline environment, browser matrix, NFR workloads/thresholds and release-case list | 09/11/2026 | 15/11/2026 |
| Execute integrated API, database, broker, telemetry and AI-worker tests | 16/11/2026 | 20/11/2026 |
| Execute system journeys, security negatives, recovery and performance scenarios | 16/11/2026 | 24/11/2026 |
| Complete research-owned final AI evaluation and link evidence | 16/11/2026 | 22/11/2026 |
| Fix defects, retest and complete release regression | 21/11/2026 | 26/11/2026 |
| Review exit criteria and freeze release candidate | 27/11/2026 | 27/11/2026 |
| Execute acceptance walkthroughs and finalize test report and limitations | 28/11/2026 | 30/11/2026 |

## 4. Test Cases

The following register is a starting set of prioritized cases, not a complete inventory of every executable test. “Existing” means related source exists; it does not mean the full scenario has passed. All cases below have execution status **Not Run in this documentation baseline**, with actual result, tester, execution date and defect link left unrecorded until execution.

For transfer to `Report5_Unit Test.xls`, retain: case ID, requirement, class/method, objective, preconditions, inputs/steps, expected result, actual result, status, tester/date and evidence/defect link. For `Report5_Test Report.xls`, additionally retain test level, role, environment/build, priority and cleanup. The actual template may require additional fields once available.

### 4.1 Unit / Component Case Register

Source paths below are relative to the repository root. Cases marked Existing are grounded in specific source scenarios; planned extensions must be implemented or executed separately.

| ID / Requirement / Priority | Preconditions and inputs | Steps | Expected result | Source / readiness |
| --- | --- | --- | --- | --- |
| UT-001 / MF04 callback / P1 | Valid completed callback; empty detections | Validate the command | Valid result: zero detections is an allowed completed analysis | Existing: `Services/AIInspectionService/UavPms.AIInspectionService.Tests/Features/AIAnalysis/ProcessAiAnalysisResultValidationTests.cs`, `CompletedCallback_ShouldAllowZeroDetections` |
| UT-002 / MF04 callback / P1 | Otherwise valid detection; confidence −0.01, then 1.01 | Validate each input independently | Both values rejected as outside normalized range | Existing: same file, `Callback_ShouldRejectConfidenceOutsideNormalizedRange` |
| UT-003 / MF04 callback / P1 | Detection box X=.8, Y=.2, Width=.3, Height=.4 | Validate command | Box crossing media extent rejected | Existing: same file, `Callback_ShouldRejectBoundingBoxThatCrossesMediaExtent` |
| UT-004 / MF02 state guard / P0 | Draft mission in isolated context; authenticated SystemAdmin | Call suspend with a reason | Business-rule exception with `INVALID_MISSION_STATE` | Existing: `Services/OperationsService/UavPms.OperationsService.Tests/Features/Missions/MissionStateMachineAndConcurrencyTests.cs`, `SuspendMissionAsync_WhenMissionIsDraft_ShouldThrowInvalidMissionStateException` |
| UT-005 / MF01 readiness / P0 | Deterministic valid baseline; expire assessment or make a required resource ineligible | Evaluate readiness and attempt mission creation | Invalid/expired assessment cannot authorize mission creation; expected reason is returned | Planned case specification; reuse `PreMissionAssessmentServiceTests.cs`, `MissionCreationFromAssessmentTests.cs` and expiry tests in Operations mission test directory |
| UT-006 / CF access / P0 | Actor outside the mission/asset's authorized region | Invoke protected query/command with actor fixture | No unauthorized record returned or modification persisted | Planned case specification; reuse Operations `Features/Gis/GeographicAccessTests.cs` and inspection authorization tests |

### 4.2 Integration, System and Acceptance Case Register

Each case requires the isolated environment in Section 3.2. Retain request/response or screenshots plus persistent-state evidence as appropriate; redact tokens and personal information. Clean up created entities or restore the run's snapshot.

| ID / Level / Requirement / Priority | Preconditions and data | Steps | Expected result | Automation basis / remaining work |
| --- | --- | --- | --- | --- |
| IT-001 / Integration / CF authentication / P0 | Test account, Redis, valid and invalid OTP fixtures | Login; verify wrong then valid OTP; use issued token; exercise refresh | Invalid OTP denied; valid flow issues usable credentials; refresh follows current session policy | Existing Identity auth Python and .NET suites; select exact assertions against current auth policy |
| IT-002 / Integration / CF GIS / P0 | Real PostGIS database; two regions and scoped users | Read/search assets and mission targets inside/outside scope; test invalid coordinates | Spatial selection and access agree with fixtures; unauthorized data is not exposed | `api-test/tests/test_asset.py`, `test_mission.py`; review explicit seed opt-in |
| IT-003 / Integration / MF02 booking / P0 | Eligible resource and two overlapping mission windows | Submit competing reservations; inspect persisted bookings | At most one incompatible booking succeeds; rejected request has no partial reservation | Related .NET concurrency tests exist; real-database simultaneous-request scenario planned |
| IT-004 / Integration / MF03 telemetry / P0 | Registered UAV; simulator; live-state observer | Publish valid telemetry, mismatched topic identity, then stop messages | Valid state updates; mismatched identity rejected; live state expires after the SRS's 30-second silence window | Reuse MQTT handler tests and simulator; deployed expiry scenario planned |
| IT-005 / Integration / MF04 analysis / P1 | Uploaded media; worker/broker; traceable request ID | Submit job, deliver result, replay callback and inspect detections | Correct job/media association and final status; replay creates no unintended duplicate result | AIInspection callback/pipeline tests; verify actual broker/worker path separately |
| IT-006 / Integration / notifications / P1 | Assigned users and unrelated user; connected SignalR clients | Dispatch mission, observe message/email history, reconnect client | Intended recipients receive expected content; unrelated user cannot receive protected events; recovery behavior recorded | Notification .NET/Python suites; full deployed recipient/reconnect checks planned |
| ST-001 / System / MF01–MF02 / P0 | Manager account, valid assets/UAV/personnel and invalid alternate fixtures | Assess readiness, create and dispatch mission, accept assignment; repeat with an expired assessment | Valid flow advances with correct resources; invalid readiness cannot bypass guards; notifications/audit retained | Component workflow and API tests reusable; frontend journey planned |
| ST-002 / System / MF03 / P0 | Dispatched mission and assigned Inspector | Try starting before prerequisites; complete check-in, targets and handover; start, report incident and complete | Early start blocked; authorized valid flow succeeds; logs and evidence remain linked to mission | Mission/field-execution/flight-log suites reusable; UI and simulator journey planned |
| ST-003 / System / MF04 / P1 | Completed mission with valid and invalid media; Analyst and Technician accounts | Upload, analyze, review detection, create maintenance ticket, submit proof and export report | Invalid media rejected; review and maintenance obey role/state rules; export matches stored approved evidence | Inspection, AI, maintenance and report tests reusable; complete deployed journey planned |
| ST-004 / System / CF security / P0 | All five role accounts; separate scopes | Repeat protected requests with missing/expired token, wrong role and other region's IDs | Denial matches contract; no unauthorized state change or evidence disclosure | Extend existing auth/geographic negatives into full role matrix |
| ST-005 / System / NFR recovery / P1 | Isolated stack and known pending analysis job | Interrupt worker/broker, restore it, retry/replay as designed | Observable failure/recovery; final business state consistent; no lost committed media or duplicate business action | Planned fault-injection run; mocks alone insufficient |
| ST-006 / System / NFR performance / P1 | Approved dataset, concurrent-user/message workload and numeric targets | Warm up; run fixed workload; retain latency, throughput, error and resource metrics | Measured values meet the pre-agreed targets; results include configuration and limits | Planned; existing concurrency cases are supporting evidence only |
| AT-001 / Acceptance / MF01–MF04 / P1 | Stable release candidate; representative role users | Walk through ST-001 to ST-003 using browser; inspect GIS, notifications and export | Users complete agreed tasks and reviewer records decision and any limitations | Planned manual walkthrough |
| AT-002 / Acceptance / MF03–MF04 AI/UAV / P1 | Versioned real worker/model and approved bench/field setup | Capture actual media/telemetry; process it; compare UI results with stored output and research evaluation | Provenance and displayed output agree; hardware/model limitations disclosed; reviewer records decision | Planned; mock AI and simulator evidence must be labeled separately |

### 4.3 Existing Suite Inventory and Execution Handoff

| Test source | Reusable scope | Evidence to retain |
| --- | --- | --- |
| [IdentityService.Tests](../../../Services/IdentityService/UavPms.IdentityService.Tests) | Auth handlers, tokens, OTP, users, storage/email utilities | TRX, test names, failures, optional coverage |
| [OperationsService.Tests](../../../Services/OperationsService/UavPms.OperationsService.Tests) | Assets/GIS, readiness, missions, telemetry, inspections, maintenance, reports and audit | TRX; distinguish in-memory component checks from real integration |
| [AIInspectionService.Tests](../../../Services/AIInspectionService/UavPms.AIInspectionService.Tests) | Analysis submission, callback lifecycle/validation and messaging | TRX and fixture/model-contract identity |
| [InspectionEvaluationService.Tests](../../../Services/InspectionEvaluationService/UavPms.InspectionEvaluationService.Tests) | gRPC evaluation service | TRX and evaluation configuration |
| [NotificationService.Tests](../../../Services/NotificationService/UavPms.NotificationService.Tests) | Consumers, handlers, jobs, email and realtime notifications | TRX; identify mocked dependencies |
| [Python service suites](../../../tests) | Identity, Operations, Evaluation and Notification API/integration suites | Runner output, endpoint/build, case outcomes and fixture details |
| [API regression tester](../../../api-test/README.md) | Health, auth, assets, missions, readiness, technical inspection and uploads | JUnit XML, pytest logs and dashboard SQLite history |
| [Playwright API specs](../../../tests/playwright-api/specs) | 14 API spec files covering auth through health | HTML report and exact target/configuration; these are not browser UI tests |

Example commands for a later controlled run, from the repository root:

```bash
# Isolated .NET tests; restore dependencies first if required.
dotnet test UavPms.sln --logger trx --results-directory TestResults

# Only after TARGET_API/AUTH_API and test credentials point to the isolated stack.
# Seed-dependent cases remain skipped unless their documented opt-in is enabled.
cd api-test
python -m pytest tests -q --junitxml=reports/junit.xml
```

For Python service runners, follow each suite's README after checking the actual script configuration. For Playwright, first replace the hosted base URL with the isolated test endpoint and inspect helper credentials; then install using the lockfile and execute `npm test` in `tests/playwright-api`. Do not launch every legacy suite indiscriminately against a shared server.

## 5. Test Reports

### 5.1 Evidence Available at the Documentation Baseline

No fresh execution result is claimed. Repository inspection identified five .NET test projects and 14 Playwright API spec files, plus Python service and pytest regression suites. These are source inventory figures, not executed test-case counts. No formal Report 5 workbook or qualifying current-run TRX/JUnit artifact was located in the inspected source inventory.

| Source | Recorded historical information | Interpretation and required follow-up |
| --- | --- | --- |
| [Operations suite README](../../../tests/OperationsService/README.md) | Claims 262 cases in its heading; the eight listed suite counts sum to 261. Listed outcomes total 220 Pass, 12 Pending, 23 Deviation and 6 Fail. | Internally inconsistent aggregate; do not report “100% passed.” Reconcile current suite discovery and rerun against the selected build. “Deviation” is not a pass without a reviewed disposition. |
| [Evaluation suite README](../../../tests/InspectionEvaluationService/README.md) | Claims 121/121 passed across five suites | Historical README assertion only. Require run timestamp, build/configuration and raw evidence before using it as current release proof. |
| Other source suites | Test implementation and scenario descriptions exist | Implementation establishes planned/reusable coverage only. Determine actual executed, skipped and failed counts from a controlled run. |
| UI, complete deployed workflows, recovery/performance, actual model/UAV acceptance | No execution evidence established during this documentation task | Planned; keep results Not Run until linked artifacts and reviewed outcomes exist. |

The historical Operations totals above are arithmetic from that README's rows, not independently observed test execution. They must not be merged with .NET, Playwright or other Python totals because scenarios may overlap and execution baselines differ.

### 5.2 Required Execution Summary

Populate one record per run and level. Use a unique run ID linking the case register, defect log and raw artifacts.

| Field | Value for this documentation baseline / required future value |
| --- | --- |
| Run ID, execution date and tester | Not applicable — documentation/source review only |
| Source baseline | `aa7f10b`; record actual tested backend/frontend/worker commits for each execution |
| Environment | Not executed; record deployment URLs, image digests, DB migrations, dependency versions, dataset and model |
| Planned / executed / passed / failed / blocked / skipped | Not measured; populate from the reconciled case list and runner artifacts |
| Pass rate | Not calculated; `Passed / (Passed + Failed) × 100`, reported alongside blocked/skipped/not-run counts |
| Execution coverage | Not calculated; `(Passed + Failed) / Planned × 100`, using one consistently defined case inventory |
| Open defects by severity | Not assessed by this documentation review; obtain from the execution defect register |
| Coverage metrics | Not collected; if available, link collector output and define included assemblies |
| Exit decision | Pending execution and review; this document does not establish release readiness |

Every defect record should include ID, related case/requirement, severity, build/environment, reproducible steps, expected/actual result, evidence, owner, status and retest result. Reviewers must distinguish product defects from fixture, environment and obsolete-test failures. A failing test becomes Pass only after successful re-execution, not merely after a code change.

### 5.3 Completion and Acceptance Analysis

Before release, reconcile all case IDs with the SRS, execute all selected P0/P1 cases, resolve Severity 1/2 defects, retest fixes, and retain the complete regression artifacts. Record every lower-priority omission, known limitation and accepted residual defect with an owner and reviewer decision. Report system performance and model metrics only with their actual workload/dataset, versions and measured results.

The present conclusion is that the repository provides a substantial reusable automated-test foundation. It does not yet provide, within the evidence reviewed for this chapter, a verified consolidated execution report for the selected release. System, non-functional and acceptance work therefore remains planned until execution evidence is collected and reviewed.
