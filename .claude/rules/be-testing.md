---
paths:
  - "Services/**/*.Tests/**"
  - "Services/**/*.IntegrationTests/**"
  - "UavPms.ApiGateway.Tests/**"
  - "tests/**"
  - "api-test/**"
---

# BE Testing

1. Chọn tầng theo `tests/TEST_CATALOG.md`: Gate 5/Tier 1 dùng xUnit in-process (`WebApplicationFactory<Program>`, PostgreSQL + JWT thật cô lập); Playwright/Python/`api-test` chỉ là regression qua Gateway.
2. **Cấm sửa assertion để che bug.** File trong `.claude/locked-tests.txt` chỉ sửa ở `SDD_PHASE=RED` và phải có Human Owner duyệt + ghi lý do vào file khóa.
3. Mỗi `FR-xxx`/`HC-xx` ≥ 1 test; bắt buộc nhánh `401` (thiếu token), `403` (sai role **và** đúng role sai vùng/assignment), `404`, `400` biên dữ liệu (rỗng, quá dài, tọa độ ngoài miền, trạng thái sai).
4. Test RED phải fail **đúng lý do** trước khi code; ghi kết quả RED vào comment `locked-tests.txt`.
5. Dữ liệu synthetic scrubbed: email `@example.test`, mật khẩu/OTP sinh trong fixture, không PII/production dump, không tọa độ thật của khách hàng.
6. Không test/fixture cho `DroneHandover`, `MockAiWorker`, ghi `DroneTelemetry`, `/alerts*`. Không mock thay hạ tầng thật ở Gate 5.
7. Test không phụ thuộc URL server chạy sẵn; probe live tách category riêng để `ci.yml` không đỏ giả.
8. Không ghi kết quả PASS/FAIL tĩnh vào README/catalog; bằng chứng = output lần chạy.
