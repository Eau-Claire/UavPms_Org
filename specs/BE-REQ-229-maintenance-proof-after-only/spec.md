# [BE-REQ-229] Minh chứng phiếu bảo trì chỉ còn ảnh sau sửa chữa (After)

- **Req ID**: `BE-REQ-229`
- **Status**: `FROZEN` (Human Owner chat 2026-12-12: "bỏ chọn Before After trong maintenance ticket bỏ luôn nha, chỉ có after thôi (không cần đổi db cũng được nhưng mà mặc định ảnh nhận là after đi)")
- **Risk Tier**: `Tier 2 (nghiệp vụ + contract FE, không migration)`
- **Owner (BA/PO)**: Human Owner
- **Named Approver**: Human Owner
- **Human-Approval-Required Zones Touched**: không
- **Supersede**: `BE-REQ-204` quy tắc "≥ 1 ảnh `Before` VÀ ≥ 1 ảnh `After`" (spec.md dòng 10, 26, 57)

---

## 1. Problem & Goal

Kỹ thuật viên không cần chọn loại ảnh Trước/Sau khi tải minh chứng. Mọi ảnh minh chứng là ảnh **sau sửa chữa**.
Không đổi DB: cột `MaintenanceProofs.ProofType` giữ nguyên, dòng `Before` cũ vẫn đọc được như dữ liệu lịch sử.

## 2. Functional Requirements

| ID | Yêu cầu |
|---|---|
| FR-001 | `POST /maintenance/tickets/{id}/proof` luôn lưu `ProofType = "After"`. Trường form `proofType` (nếu FE cũ còn gửi, kể cả `Before` hay giá trị lạ) bị bỏ qua, **không** trả `400 INVALID_PROOF_TYPE`. Response `proofType = "After"`, `afterRepairImageUrl` có giá trị. |
| FR-002 | Gửi nghiệm thu (`InProgress → PendingVerification`) cần ≥ 1 minh chứng `After` chưa xóa; **không** còn đòi ảnh `Before`. Thiếu → `400 REPAIR_PROOF_AFTER_REQUIRED`. Các trường kỹ thuật BE-REQ-204 giữ nguyên. |
| FR-003 | Đóng phiếu (`PUT /maintenance/tickets/{id}/close`) cần ≥ 1 minh chứng `After` chưa xóa; thiếu → `400 REPAIR_PROOF_AFTER_REQUIRED`. `VerificationNotes` giữ nguyên. |
| FR-004 | Dữ liệu cũ: minh chứng `Before` đã lưu vẫn trả trong chi tiết phiếu / biên bản như trước (không xóa, không đổi). |

## 3. Hard Constraints

- HC-01: Quyền giữ nguyên (upload chỉ Technician được giao; ngoài vùng 404; thiếu token 401).
- HC-02: Không migration, không đổi schema.

## 4. Contract

- `openapi.json`: mô tả `proofType` là trường cũ bị bỏ qua (luôn `After`). Mã lỗi `REPAIR_PROOF_BEFORE_AFTER_REQUIRED` thay bằng `REPAIR_PROOF_AFTER_REQUIRED`.
- `HANDOFF.md` D-36: FE bỏ ô chọn Trước/Sau, bỏ gửi `proofType`, đổi thông báo lỗi.
