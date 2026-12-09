# [BE-REQ-211] Inline detection evaluation

- **Status:** FROZEN (Human Owner: Bu, approval DUYỆT BE-REQ-211).
- **Source:** [GitHub #186](https://github.com/Eau-Claire/UavPms_Org/issues/186)
- **Risk:** Tier 1 (internal transport removal).
- **Protected scope:** Human Owner approved removal of only the obsolete InspectionEvaluationService CI test entry and necessary transport changes/relocation in locked tests without changing scoring expectations. No other workflow changes.

## Requirements
- **FR-001:** WHEN the AI result pipeline evaluates a detection, THE AIInspectionService SHALL evaluate it in-process behind the existing interface and produce the same successful-path severity, risk, priority, immediate-alert and reason as the old engine.
- **FR-002:** WHEN evaluation is requested, THE service SHALL read fresh Ai:* settings, keep range validation and preserve the previous static defaults on missing/unusable settings. Existing separate analyst/category urgency rules do not change.
- **FR-003:** WHEN deploying the backend, THE runtime SHALL no longer provide an internal inspection evaluation gRPC client/server, protobuf contract, container or dependency. No public endpoint is added.
- **HC-01:** REST, OpenAPI/index bytes, DB schema, public error/status behavior, and all MQTT/RabbitMQ/Hangfire behaviors remain unchanged.
- **HC-02:** No secret logging or production action; no changes for issues #187/#188.
