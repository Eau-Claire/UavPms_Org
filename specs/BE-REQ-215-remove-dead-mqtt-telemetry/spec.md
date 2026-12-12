# BE-REQ-215 — Remove dead backend MQTT telemetry

- Status: FROZEN
- Source: [GitHub #195](https://github.com/Eau-Claire/UavPms_Org/issues/195)
- Baseline: `spec/v3-scope` at `1eb5ab6261d657db3ae7d3da217f0de4dc8689a3`.
- Tier: 2 according to the issue and Owner request (retiring unused surfaces, no new authorization). Apply the stricter RED → LOCK → GREEN and Gateway regression gates because the repository lists Ocelot/SignalR/MQTT as Tier 1 touchpoints. Approved by Human Owner (2026-12-11).

## Requirements

- **FR-001.** WHEN OperationsService starts without any `Mqtt__*` variables, the backend SHALL start without subscribing to an MQTT broker. Remove MQTTnet from Operations infrastructure and test projects; remove `MqttDroneConsumer`, `MqttDroneMessageParser`, `MqttOptions`, `TelemetryRamStore`, `DroneTelemetryService`, `DroneTelemetryMaintenanceJob`, `TelemetryScope`, both live-state implementations, `IDroneLiveStateService`, `DroneTelemetryDtos`, `TelemetryHub`, `TelemetrySubscriptions` and their registrations. Retain `DroneScope`; remove stale telemetry references without altering inventory visibility. Remove MQTT config from Operations appsettings and Compose; remove both hub routes from `ocelot.json` **and** `ocelot.Development.json`; remove the latest telemetry REST action. Preserve `/hubs/notifications`.
- **FR-002.** WHEN a caller requests `GET /drones/available` or the compact `GET /drones?availableOnly=true`, the API SHALL return only visible UAVs with persisted `DroneOperationalStatus.Available` AND `DroneStatus.Idle`, without requiring any packet or using `online`. Reconcile the detailed-list `availableOnly` branch to the same predicate; preserve its filters and response shape. `includeInactive` affects normal inventory, not what qualifies as available. Existing direct scope, soft-delete and status lookup rules continue to apply.
- **FR-003.** WHEN compact inventory or status is read through `GET /drones`, `/drones/available`, `/drones/{id}/status`, or existing alias `/drones/{id}?live=true`, the handlers SHALL read persisted inventory only. Q1 proposal: keep `DroneDto` names/types including historically named `operationalStatus` (still FlightStatus for the compact DTO, unlike UavDetailsDto). Return persisted `BatteryLevel` as `battery`; keep `online=false` as the legacy **no backend live data** placeholder (not a measured offline status), and null for unavailable last-seen/location fields. No new field/envelope or change to detailed inventory. FE live truth remains in its MQTT stream; no FE edit in this slice.
- **FR-004.** WHEN a valid mission completes, the lifecycle SHALL still release resources and run existing completion side effects without deriving a flight log or UAV last-known values from telemetry. Remove `TrySaveFlightLogFromTelemetryAsync`, `PersistDroneLastKnownStateAsync` and the telemetry-store constructor argument. Keep `POST /missions/{id}/flight-log`, `GET /missions/{id}/flight-logs`, and flight-controller pairing/history (including binding `lastSeenAt`).
- **FR-005.** WHEN the removed endpoints are requested through Gateway, they SHALL no longer route to a telemetry handler. Re-export OpenAPI from Gateway, regenerate `api-index.md` and remove obsolete W-11/telemetry schema if unreferenced. Verify a one-operation deletion relative to baseline; no unrelated operation/schema, RBAC or payload changes. Update `realtime-events.md`, `rbac-matrix.md`, `HANDOFF.md`, `MASTER_SYSTEM_SPEC.md` and affected engineering diagrams/AGENTS references per #195 at implementation, not PLAN. Supersede D-03 and only the backend bridge part of D-02 per the approved Q3 decision; describe FE-direct MQTT/WSS, separate notification hub, and flight-log submission.

## Hard constraints

- **HC-01 (C-02/C-04):** REST inventory visibility is not telemetry authorization. Do not weaken broker per-mission topic ACL, short-lived credentials, or C-04 InProgress/RAM-only rules. Do not assume FE-direct connectivity proves topic isolation. Q3 supersedes the D-02 blocking condition for this backend-only removal. Broker policy remains unchanged; its verification is deferred, not claimed.
- **HC-02 (C-03/C-05):** Keep `DroneTelemetry` entity/DbSet/table/migrations unchanged, no reads/writes from the retired runtime path. No new migration, edits to IdentityService, workflows, repo-local UserSecretsId, secret files or shared/production DB. Preserve request guards, existing response shape and notification behavior; do not synthesize telemetry.
- **HC-03 (C-07):** Supersede only `BE-REQ-005 FR-009` backend REST/hub transport and its in-process access/revocation tests. Preserve policy intent and broker authorization in FR-009 and `BE-REQ-214 HC-02`; do not reopen inventory/missions/MF01/write guards. Follow the file/line approvals in acceptance.md.

## Owner decisions (approved 2026-12-11)

1. Keep the compact legacy DTO, `?live=true` alias and above placeholder semantics? Recommend yes.
2. Approve exactly the C-07 supersede/fixture edits in acceptance.md? Recommend yes; keep all other locked assertions intact.
3. Capstone decision: FE ↔ EMQX direct; D-02 proof is not a gate for removing dead BE code. Quyết định tạm / backlog ngoài phạm vi đồ án: verify mission topic ACL, denied foreign/revoked access, and short-lived credentials on an isolated broker. No broker or FE changes in this slice.
4. Agree to retain issue Tier 2 label but apply Tier 1 RED/LOCK and Gateway checks? Recommend yes.

## Out of scope

No new relay, FE/broker implementation or ACL changes, schema cleanup, deployment, VPS .env cleanup or GitHub issue state changes. Owner may clean obsolete VPS variables separately after deployment.
