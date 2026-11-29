# Backend stabilization regression evidence

## 2026-11-28 — AI operational access policy

- Historical HEAD: `4dd19a292e9dbf030c4ec9c362dc9149557c3325`; dirty working tree, not a release candidate identity.
- Frozen source: `specs/BE-REQ-005-final-rc/spec.md` FR-001/002/004; Human approved BD-02.
- Provider: EF InMemory; caller mocked. These are supplemental policy tests, not PostgreSQL/JWT/HTTP acceptance.
- SDK previously checked: .NET 9.0.123. Test target: net9.0.
- Command: `dotnet test Services/AIInspectionService/UavPms.AIInspectionService.Tests/UavPms.AIInspectionService.Tests.csproj --no-restore --filter FullyQualifiedName~MissionAccessPolicyTests --verbosity quiet`.
- RED: 11 total, 9 passed, 2 failed, 0 skipped. Failures: AssignedAnalyst_RequiresExplicitRegion_AndRevocationApplies; Manager_DoesNotInheritChildRegionOrCreatorAccess.
- Locked exact test path in `.claude/locked-tests.txt` before production correction; existing BE-REQ-101 locks unchanged.
- GREEN after MissionAccessPolicy correction: 11 total, 11 passed, 0 failed, 0 skipped. Actual process exit 0.
- Superseded expectations: unassigned regional Analyst could review/upload and child region inheritance. New expectations deny these and add assigned+scope positive case, scope revocation and Manager+Analyst union without review escalation.
- `git diff --check`: exit 0 after correction.
- SQL list parity RED: 5 cases, 4 passed, 1 failed (assigned Analyst without region grant leaked through the old list predicate). Exact new test file locked before correction. GREEN: 5/5 with EF InMemory; not PostgreSQL evidence.
- Full AI project regression after correction: 88 total, 86 passed, 2 failed. Failures were the obsolete Manager retry role assertion and a Pair A fixture with active Analyst assignment but no explicit region grant. The assertion was aligned with BD-11; the fixture now grants its mission region without weakening the authorization check.
- Full AI project regression rerun: `dotnet test Services/AIInspectionService/UavPms.AIInspectionService.Tests/UavPms.AIInspectionService.Tests.csproj --no-restore --verbosity quiet`: 93 passed, 0 failed, 0 skipped, exit 0. Provider for new policy/list tests: EF InMemory; caller mocked.
- Operations inspection authorization focused regression: `dotnet test Services/OperationsService/UavPms.OperationsService.Tests/UavPms.OperationsService.Tests.csproj --no-restore --filter FullyQualifiedName~InspectionAuthorizationTests --verbosity quiet`: 4 passed, 0 failed, 0 skipped, exit 0 after updating obsolete `UserCanAccessAsync` mocks to `CurrentUserCanViewAsync`.
- Independent Judge: CHANGES_REQUESTED. Actual PostgreSQL list/detail SQL translation, mission B referencing tower A, authenticated API/JWT 401/403, and expanded assignment/role revocation matrix remain open. An initial sandboxed Docker check had socket permission denied; the approved elevated check returned Docker server 29.10.0. No PostgreSQL test has run yet.
- No Gate 5 integration pass or full-release approval claimed.

## 2026-11-29 — Continuation

- Rechecked focused Operations inspection authorization: 4/4 passed, exit 0.
- Rechecked full AI test project: 93/93 passed, exit 0; the focused Pair A failure was `DEFECT_REVIEW_DENIED` before its fixture received an explicit mission-region grant.
- Docker server 29.10.0 was reachable with approved elevated access. A containerized AI PostgreSQL/API acceptance test has not yet been added or run; AC-AI07/08/10 remain NOT_RUN.
- `git diff --check`: exit 0. Working tree remains dirty with pre-existing Claude WIP and unrelated user files preserved. No commit, push or PR claimed.

## 2026-11-29 — Slice A Gate 5: PostgreSQL + API/JWT (Claude)

- New project `Services/AIInspectionService/UavPms.AIInspectionService.IntegrationTests` (added to `UavPms.sln`). Provider: Testcontainers `postgis/postgis:16-3.4`, schema from the real OperationsService migrations (shared-DB owner). Pipeline: real AI API via `WebApplicationFactory`, real JWT Bearer (HMAC test key), real `MissionAccessPolicy` + `AnomalyRepository` SQL. No RabbitMQ configured, so the API uses its built-in `NoOpEventPublisher`; hosted services removed.
- Command: `dotnet test Services/AIInspectionService/UavPms.AIInspectionService.IntegrationTests`.
- Cases (`AiAccessAcceptanceTests`):
  - `AdminAndManager_ListAndDetail_FollowExplicitRegionOnly`: AC-AI01, AC-AI02 (other creator, creator without grant), AC-AI03 (parent grant does not reach child), AC-AI07 (mission B referencing tower A is denied to Manager A in list and detail; null TowerId mission A visible), AC-AI08 list = detail.
  - `FieldRoles_NeedMatchingAssignmentAndExplicitRegion`: AC-AI04 (assignment + region; missing region; region only; account role mismatching assignment role), AC-AI06 (Manager+Analyst via Manager), Inspector/Technician detail.
  - `ReviewAndRetry_DeniedWithoutAnalystAssignment_AndNothingIsWritten`: AC-AI05, AC-AI10 403 envelope (`success=false`, `errorCode=FORBIDDEN`), anomaly stays Pending, no AIAnalysisRun created; Manager retry denied (BD-11).
  - `RevokingRegionOrAssignment_DeniesTheNextRequest`: AC-AI09 (remove grant, revoke assignment, token without qualifying role).
  - `MissingOrInvalidJwt_Returns401`: AC-AI10 (no token, wrong signing key).
- RED: the three Slice A production files temporarily replaced by `HEAD` (`4dd19a2`) versions → 5 total, 1 passed, 4 failed (regional leaks via tower/region, assigned Analyst without region visible, revocation ineffective, regional Analyst review reached business validation: 400 instead of 403). 401 test passes on both sides (JWT pipeline unchanged). Files restored byte-identical (`cmp`).
- GREEN: 5/5 passed, exit 0. Full AI unit project rerun: 93/93 passed.
- Test files locked in `.claude/locked-tests.txt` after RED.
- Not covered here: AC-AI06 upload on Completed mission through HTTP (policy-level only); Operations/SignalR parity (subsequent slice). Independent Judge for Slice A still required. No commit, push or PR.

## 2026-11-29 — Batch Operations/SignalR + báo cáo + cách ly standalone (Claude)

- Phạm vi: FR-001/002 phía Operations, FR-004, FR-009 (REST + Hub + thu hồi kết nối đang mở), FR-010 (BD-06/07), BD-11 (Manager không chạy lại AI đã ở Slice A), báo cáo theo vùng, FR-005/FR-015 cách ly standalone (không phiếu/cảnh báo/báo cáo).
- Code chính: `RegionScope` (chỉ vùng trực tiếp), `MissionScope`, `DroneScope`, `TelemetryScope` (mới), `TelemetrySubscriptions.cs` (registry + `TelemetryAccessRevalidator`), `TelemetryHub`, `DroneTelemetryService`, `MissionLifecycleService`, `UploadInspectionImageCommandHandler` (bỏ ctor rút gọn, bỏ nhánh publish không qua outbox), `PreMissionAssessmentService`, `UavManagementService`, `ReportRepository`, `MaintenanceTicketService`, `GeographicAccessFilter`, `MissionCodes` (Shared), 2 handler duyệt (AI + Operations).
- Test mới (khóa): `Be005OpsAccessTests` (5), `Be005ReportScopeTests` (2). Mutation RED 2/5; test standalone bắt NRE thật trước khi sửa.
- Test cũ ghi luật bị BD thay thế đã đảo kỳ vọng kèm chú thích BD; fixture thiếu vùng được bổ sung (`Tests/Common/TestRegion.cs`).
- Kết quả: `dotnet build UavPms.sln -c Release` OK; `dotnet test UavPms.sln -c Release` mọi project xanh (Ops unit 439, Ops integration 149, AI unit 93, AI integration 5, các project khác không đổi).
- Còn mở: `docs/RBAC_PERMISSIONS.md` §6. Chưa Judge, chưa push/PR.
