# BE-REQ-215 — Acceptance (Gate 5)

- Status: FROZEN
- Approved By/Date: Human Owner / 2026-12-11 (Q1–Q4 approved).
- Baseline: `1eb5ab6261d657db3ae7d3da217f0de4dc8689a3`.

| Requirement | Given / When / Then | Planned evidence |
|---|---|---|
| FR-001 / FR-005 | With isolated config and no Mqtt__* keys, OperationsService starts; Gateway has no telemetry hub routes in production or development; former telemetry latest GET and negotiate no longer route; notification hub remains. | Host/in-process Gateway checks, compiled dependency/source scan; leave unrelated startup/auth infrastructure intact. |
| FR-002 / HC-01 | Given idle+Available, Flying+Available, idle+Unavailable/Reserved/Maintenance, and otherwise eligible UAVs in another region or soft-deleted, return only visible Available+Idle UAVs without packets. Compare compact, detailed and dedicated available lists. | Gate 5 authenticated PostgreSQL; verify direct Manager scope / no parent inheritance, SystemAdmin bypass, and unauthenticated 401. |
| FR-003 | Compact list/status/legacy live alias preserve JSON field names/types; battery comes from persisted inventory; no fabricated telemetry; detailed inventory and includeInactive keep their existing shape. Unknown and out-of-scope status lookup keep existing guards. | Gateway-compatible JSON test and regression for lookup 404 / existing denial behavior. |
| FR-004 | Complete otherwise valid mission; resources released and already-persisted flight logs retained, no extra log and no new last-known state. Existing POST then GET flight-log remains usable; invalid input/unauthorized caller retain existing 400/403 behavior. FC pair, detail/history and lastSeenAt unchanged. | PostgreSQL integration and existing BIST/FC + completion suites. |
| FR-005 / HC-02 | Gateway-exported contract differs only by removed latest telemetry operation and its unused schema/W-11. Compare both Compose/Gateway configurations and verify no migration, workflow, Identity, UserSecretsId or FE changes. | Semantic OpenAPI diff + generated index + doc checks. |
| HC-01 / Q3 | Isolated FE→EMQX WSS proof with scoped, short-lived authorization shows authorized mission subscription succeeds; a foreign/unauthorized or revoked subscriber cannot receive protected telemetry. No production broker probing or credential disclosure. | Deferred backlog by Human Owner (Q3); no pre-freeze gate for this BE-only slice. Backend route tests do not establish broker authorization. |

## C-07 decisions (Q2)

All paths below are under `Services/OperationsService/UavPms.OperationsService.IntegrationTests/`. Baseline source line numbers (lock-list entry in parentheses). No unrelated assertions change. Prefer an existing stable public assembly marker such as `DronesController` for `WebApplicationFactory<T>`; keep existing fixture behavior and tracked files locked.

| Locked source baseline lines (lock list) | Exact change proposed |
|---|---|
| Be101ApiFactory.cs:25–27,46 (9) | Change entry marker/comment; remove MQTT-disable override; leave all fixtures and dependent suites' assertions unchanged. |
| Be005OpsAccessTests.cs:8,183–201,206–236 (28) | Retire only `Telemetry_AdminManagerAndAssignedInspector_AnalystTechnicianDenied_InventoryIsNotEnough` and `OpenTelemetryConnection_LosesGroups_WhenRegionIsRevoked`, plus resulting unused imports. Cover removed routes in the new Gate 5 test; preserve broker access obligations (HC-01) and all other tests. |
| Be204MaintenanceV3Gate5Tests.cs:67,82 (145) | Assembly marker/import and remove MQTT-disable override only. |
| Be205MissionCompleteAndMediaListGate5Tests.cs:64,79 (155) | Same fixture-only edits. |
| Be205CancelInProgressRegressionTests.cs:56,71 (158) | Same fixture-only edits. |
| Be207GisAssetAnchorGate5Tests.cs:70,85 (160) | Same fixture-only edits. |
| Be208NoDeleteDeactivateReactivateGate5Tests.cs:76,91 (165) | Same fixture-only edits. |
| Be209TwoLevelRegionGate5Tests.cs:78,93 (169) | Same fixture-only edits. |
| Be210EmergencyByCategoryGate5Tests.cs:71,86 (174) | Same fixture-only edits. |
| Be206ReportsV3Gate5Tests.cs:263,275 (191) | Same fixture-only edits. |

Additional impacted files not directly listed in locked-tests.txt at this baseline: `Be214MissionConfirmRegressionTests.cs:10,63` fixture marker only; `BottomUpModularIntegrationTests.cs:398–584,1100–1251` replace Level 3 telemetry auto-log segment with explicit flight-log plus completion/resource-release regression, retire obsolete Level 8 ingestion/purge case; preserve other cases, including Level 6 pairing. Retire Ops unit `Features/Drones/MqttDroneHandlersTests.cs` and its test-only MQTTnet dependency. Preserve BE-REQ-005 FR-010. Record approved supersede reason and exact scope in lock manifest during TEST, retaining locking elsewhere.

## Execution after approval

1. FROZEN spec/acceptance/RTM after Q1–Q4. Write targeted test(s) against current runtime without referencing deleted classes; prove RED for persisted availability, removal and no auto-log where reproducible; report regression cases already GREEN separately. Lock new tests and apply only approved fixture/supersede adjustments in TEST.
2. After CODE, run `dotnet build UavPms.sln -c Release`; use `CI=true` on isolated Docker/PostgreSQL for Operations unit/integration and solution regression. Record actual counts/skips and any unavailable environment, never mark skipped as pass.
3. Start Operations with no MQTT settings against isolated dependencies; export via `scripts/export-openapi.ps1` from local Gateway; regenerate via `node scripts/sync/generate-api-index.mjs`; check contract artifacts and retained routes. No code commit/push or deployment without instructions.
