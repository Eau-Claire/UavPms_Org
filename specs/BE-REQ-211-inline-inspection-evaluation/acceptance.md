# BE-REQ-211 acceptance

Approved by Human Owner Bu (DUYỆT BE-REQ-211).

| Requirement | Evidence |
|---|---|
| FR-001 | Reuse engine scoring tests including thresholds, severity, risk and urgent outputs. |
| FR-002 | Reuse dynamic threshold/default tests; replace the gRPC transport capture in the locked AI settings test with an assertion on the in-process result while retaining the settings assertions. |
| FR-003 | RED test rejects gRPC registration; GREEN requires no evaluation server in the solution or compose and no live client/config pointers. |
| HC-01 | Existing AI pipeline tests and unchanged SHA256 of OpenAPI and API index. |
| HC-02 | Review changed paths; no deploy, schema, or asynchronous topology changes. |

Verification: Release build; CI=true targeted tests; full Gate 5 when isolated Docker dependencies are available.
