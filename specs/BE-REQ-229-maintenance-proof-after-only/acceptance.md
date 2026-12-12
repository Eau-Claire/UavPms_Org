# Acceptance — BE-REQ-229 (FROZEN · Human Owner chat 2026-12-12)

| ID | Kịch bản | Kỳ vọng |
|---|---|---|
| FR-001 | Technician upload minh chứng không gửi `proofType`, gửi `Before`, gửi `abc` | Cả 3: `200`, `proofType = "After"`, có `afterRepairImageUrl` |
| FR-002 | Phiếu InProgress chỉ có 1 ảnh `After`, gửi nghiệm thu đủ trường kỹ thuật | `PendingVerification` |
| FR-002 | Phiếu InProgress không có ảnh (hoặc chỉ có `Before` cũ) | `400 REPAIR_PROOF_AFTER_REQUIRED` |
| FR-003 | Đóng phiếu PendingVerification chỉ có ảnh `After` | `Closed` |
| FR-004 | Phiếu có dòng `Before` cũ | chi tiết phiếu vẫn trả dòng đó với `proofType = "Before"` |
| HC-01 | Upload: thiếu token / Manager / Technician khác vùng | `401` / `403` / `404` như trước |

## Test

- Sửa hẹp test khóa có assertion Before/After (Human Owner duyệt bằng chính yêu cầu này, ghi `locked-tests.txt`):
  `DefectImageAsBeforeProofTests`, `Be005WorkflowRulesTests`, `Be204MaintenanceV3*`, và fixture còn upload `Before` để qua nghiệm thu.
- Mới: `Be229MaintenanceProofAfterOnlyTests` (unit, InMemory).
