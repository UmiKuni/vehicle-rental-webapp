# Báo cáo lỗi — Module `Audit`

- **Module chính:** `Audit`
- **Các module / thành phần liên quan:** `Host (Wolverine / ForwardedHeaders)`, `Pricing`, `Payments`, `Users`, `Fleet`, `Bookings`, `Handover`, `Reviews`, `Support`
- **Ngày kiểm tra:** `2026-12-19` (commit `6b0a935`)
- **Tổng số lỗi:** **6 lỗi** — `2 P0 (Khẩn cấp)` | `1 P1 (Cao)` | `2 P2 (Trung bình)` | `1 P3 (Thấp)`

---

## Bảng tóm tắt nhanh

| ID | Ưu tiên | Lỗi | Module liên quan | Vị trí chính |
|---|---|---|---|---|
| `AUD-01` | **P0** | `MaskPii` phá hỏng số JSON `>= 10M VND` thành JSON lỗi (`22P02`) → mất log audit vĩnh viễn | `Audit`, `Pricing`, `Payments`, `Host (Wolverine)` | `AuditLogEntry.cs:14, 99-127`, `AuditRecorder.cs:165-174` |
| `AUD-02` | **P0** | Tin cậy thẳng `X-Forwarded-For` chưa validate/truncate → giả mạo IP & tràn `varchar(64)` né log audit | `Audit`, `Host (ForwardedHeaders)` | `AuditRecorder.cs:145-153`, `AuditLogEntryConfiguration.cs:26-44` |
| `AUD-03` | **P1** | Endpoint `/entity` & `/actor` không phân trang và ném `ArgumentException` → HTTP `500` | `Audit` | `AuditEndpoints.cs:67-82`, `AuditLogRepository.cs:82-111` |
| `AUD-04` | **P2** | Lệch clamp `pageSize` (`>100` → `10`), thiếu check `from > to`, trả entity thô & `404` rỗng | `Audit` | `AuditEndpoints.cs:30-65`, `AuditLogRepository.cs:32-33` |
| `AUD-05` | **P2** | Thiếu audit trail trên các endpoint nhạy cảm (`Users`, `Handover`, `Bookings`, `Support`, `Fleet`) | `Audit`, `Users`, `Handover`, `Bookings`, `Support`, `Fleet` | `UsersEndpoints.cs`, `HandoverEndpoints.cs`, `BookingEndpoints.cs`, `SupportEndpoints.cs`, `FleetEndpoints.cs` |
| `AUD-06` | **P3** | Dead code `IAuditedAction`, `AuditedAction` và overload `RecordAsync(IAuditedAction, ...)` | `Audit` | `IAuditedAction.cs`, `AuditedAction.cs`, `AuditRecorder.cs:42-62` |

---

## Chi tiết từng lỗi

### `AUD-01`: `AuditLogEntry.MaskPii` phá hỏng số tiền `>= 10.000.000 VND` thành JSON lỗi (`22P02`) → mất log audit vĩnh viễn
- **Mức độ ưu tiên:** `P0 — Khẩn cấp (Critical)`
- **Module:** `Audit`
- **Module liên quan:** `Pricing`, `Payments`, `Host (Wolverine)` (và mọi module có số 8–12 chữ số trong payload audit)
- **Vị trí code:**
  - `be/src/Modules/Audit/CarRental.Modules.Audit/Entities/AuditLogEntry.cs:14, 99-100, 114-127` (`CccdOrGplxRegex`, `MaskPii`)
  - `be/src/Modules/Audit/CarRental.Modules.Audit/Data/Configurations/AuditLogEntryConfiguration.cs:46-52`
  - `be/src/Modules/Audit/CarRental.Modules.Audit/Services/AuditRecorder.cs:165-174` (`SerializeState`)
- **Mô tả lỗi:**
  - `MaskPii` áp regex `\b\d{8,12}\b` trực tiếp lên chuỗi JSON thô, thay bằng `***...xyz`.
  - Mọi số tiền VND `>= 10.000.000` (không có ngoặc kép, ví dụ `DepositAmount: 15000000` ở `PricingEndpoints.cs:65`, `OriginalAmount`/`RefundedAmount` ở `PaymentEndpoints.cs:201, 272`) bị biến thành `"depositAmount":*****000` — **JSON sai cú pháp**.
  - Ngoài ra, regex còn làm hỏng ngày `YYYYMMDD`/timestamp/đoạn cuối UUID, nhưng lại **bỏ sót PII thật** như email, họ tên, địa chỉ, SĐT có dấu gạch (`090-123-4567`).
  - `AuditRecorder.SerializeState` (`lines 170-171`) trả thẳng chuỗi `string` không encode JSON; nếu truyền chuỗi thường cũng làm lỗi `jsonb`.
- **Hậu quả nếu không sửa:**
  - **Mất vĩnh viễn nhật ký audit cho đúng các giao dịch giá trị cao nhất (>= 10 triệu VND):** API nghiệp vụ vẫn trả `200 OK`, nhưng message `RecordAuditEntry` chạy nền bị PostgreSQL từ chối (`22P02: invalid input syntax for type json`), retry thất bại rồi rơi vào DLQ → không còn bằng chứng ai đã cấu hình cọc hay hoàn tiền lớn!
  - PII thật (email, địa chỉ, SĐT có format) vẫn lộ nguyên văn trong bảng `audit.audit_log_entries`.
- **Kết quả mong đợi:**
  - Parse payload bằng `System.Text.Json.Nodes.JsonNode` và **chỉ mask giá trị kiểu `string`** theo danh sách tên field nhạy cảm (`cccd`, `cmnd`, `gplx`, `identity*`, `license*`, `email`, `phone*`, `taxCode`, `password`, `token`) + regex email/SĐT (tuyệt đối không sửa JSON number).
  - Trong `SerializeState`, luôn encode string thuần bằng `JsonSerializer.Serialize(str)` nếu không phải JSON hợp lệ.

---

### `AUD-02`: Tin cậy `X-Forwarded-For` chưa validate/truncate → giả mạo IP & né ghi log audit
- **Mức độ ưu tiên:** `P0 — Khẩn cấp (Critical)`
- **Module:** `Audit`
- **Module liên quan:** `Host (ForwardedHeadersMiddleware)`
- **Vị trí code:**
  - `be/src/Modules/Audit/CarRental.Modules.Audit/Services/AuditRecorder.cs:145-153` (`ResolveIpAddress`)
  - `be/src/Modules/Audit/CarRental.Modules.Audit/Entities/AuditLogEntry.cs:97`
  - `be/src/Modules/Audit/CarRental.Modules.Audit/Data/Configurations/AuditLogEntryConfiguration.cs:26-44`
- **Mô tả lỗi:** `ResolveIpAddress` đọc thẳng header `X-Forwarded-For` thô từ client (không có `ForwardedHeadersMiddleware` kiểm tra proxy tin cậy) và không kiểm tra định dạng IP hay độ dài tối đa `64` ký tự. Tương tự, `Action`, `EntityName`, `EntityId` chưa kiểm tra giới hạn `varchar(128)`.
- **Hậu quả nếu không sửa:**
  - **Giả mạo nguồn gốc truy cập:** Kẻ tấn công gắn `X-Forwarded-For: 1.2.3.4` để ghi sai IP trong audit log.
  - **Né hoàn toàn audit log (Audit Evasion):** Chỉ cần gửi header `X-Forwarded-For` dài `>64` ký tự, thao tác nghiệp vụ vẫn thành công bình thường nhưng `AuditCommandHandlers` nổ lỗi PostgreSQL `22001` (`value too long for type character varying(64)`) và **mất toàn bộ dấu vết audit của kẻ tấn công**!
- **Kết quả mong đợi:**
  - Cấu hình `UseForwardedHeaders()` với `KnownProxies`/`KnownNetworks` tin cậy ở `Program.cs` và chỉ đọc `HttpContext.Connection.RemoteIpAddress`.
  - Validate bằng `IPAddress.TryParse`, fallback `"0.0.0.0"` nếu sai/dài `>64` ký tự; kiểm tra max-length `128` cho `Action`, `EntityName`, `EntityId` trong `AuditLogEntry.Record`.

---

### `AUD-03`: Endpoint `/entity` & `/actor` không phân trang và ném `ArgumentException` → HTTP `500`
- **Mức độ ưu tiên:** `P1 — Cao (High)`
- **Module:** `Audit`
- **Module liên quan:** Không
- **Vị trí code:**
  - `be/src/Modules/Audit/CarRental.Modules.Audit/Endpoints/AuditEndpoints.cs:67-82`
  - `be/src/Modules/Audit/CarRental.Modules.Audit/Data/Repositories/AuditLogRepository.cs:82-111`
- **Mô tả lỗi:**
  - Gọi `GET /api/audit/actor/00000000-0000-0000-0000-000000000000` hoặc `GET /api/audit/entity/%20/%20` làm `AuditLogRepository` ném `ArgumentException`, không được `ApiExceptionHandlingMiddleware` map sang `400`.
  - Cả 2 endpoint gọi `.ToListAsync(ct)` trả toàn bộ lịch sử không giới hạn số lượng.
- **Hậu quả nếu không sửa:**
  - Tham số rỗng/không hợp lệ trả HTTP `500` thay vì `400 Bad Request`.
  - Khi một Admin hoặc xe/user có hàng chục nghìn bản ghi audit, gọi 2 endpoint này gây tải nặng DB, tốn RAM đột biến và dễ timeout/OOM API host.
- **Kết quả mong đợi:** Validate tham số ngay ở endpoint (trả `400 ProblemDetails`) và thêm phân trang (`page`, `pageSize` giới hạn `1–100`) dùng chung `GetPagedAsync`.

---

### `AUD-04`: Lệch clamp `pageSize`, thiếu kiểm tra `from > to`, trả entity thô & `404` rỗng
- **Mức độ ưu tiên:** `P2 — Trung bình (Medium)`
- **Module:** `Audit`
- **Module liên quan:** Không
- **Vị trí code:**
  - `be/src/Modules/Audit/CarRental.Modules.Audit/Endpoints/AuditEndpoints.cs:30-65`
  - `be/src/Modules/Audit/CarRental.Modules.Audit/Data/Repositories/AuditLogRepository.cs:32-33`
- **Mô tả lỗi:**
  - `AuditEndpoints.cs:31` reset `pageSize > 100` về `10`, mâu thuẫn với `AuditLogRepository.cs:33` (`Math.Clamp(pageSize, 1, 100)`) và các module khác (trả `400`).
  - Không kiểm tra `from > to`; trả trực tiếp domain entity `AuditLogEntry` thay vì DTO; `GET /api/audit/{id}` trả `Results.NotFound()` rỗng không theo chuẩn `ProblemDetails`.
- **Hậu quả nếu không sửa:** Hành vi API thiếu nhất quán cho FE/client, dễ gây hiểu nhầm khi lấy 10 bản ghi thay vì 100 hoặc nhận trang rỗng khi truyền ngược `from`/`to`; lộ cấu trúc nội bộ domain entity nếu sau này thêm field nhạy cảm.
- **Kết quả mong đợi:** Trả `400 Validation` khi `page`/`pageSize` sai hoặc `from > to`, map sang `AuditLogEntryDto` trong `Audit.Contracts`, và trả `ProblemDetails` cho `404`.

---

### `AUD-05`: Thiếu audit trail trên nhiều thao tác nhạy cảm của hệ thống
- **Mức độ ưu tiên:** `P2 — Trung bình (Medium)`
- **Module:** `Audit` (tích hợp chéo)
- **Module liên quan:** `Users`, `Handover`, `Bookings`, `Support`, `Fleet`
- **Vị trí code:**
  - `be/src/Modules/Users/CarRental.Modules.Users/Endpoints/UsersEndpoints.cs:54, 95, 134, 151` (`logout`, `reset-password`, `POST/DELETE /me/oauth/{provider}`)
  - `be/src/Modules/Handover/CarRental.Modules.Handover/Endpoints/HandoverEndpoints.cs:24, 77, 95, 201` (tạo handover, cập nhật tình trạng, xác nhận bàn giao)
  - `be/src/Modules/Bookings/CarRental.Modules.Bookings/Endpoints/BookingEndpoints.cs:100, 116, 135, 154` (approve/reject/cancel/owner-cancel)
  - `be/src/Modules/Support/CarRental.Modules.Support/Endpoints/SupportEndpoints.cs:20` (`POST /api/support/tickets` — đóng băng cọc)
  - `be/src/Modules/Fleet/CarRental.Modules.Fleet/Endpoints/FleetEndpoints.cs:168-183, 226-235, 295` (thao tác xe của Owner)
- **Mô tả lỗi:** Chỉ các thao tác `AdminOnly` và một số API tài chính/KYC/Pricing/Availability có audit; nhiều thao tác ảnh hưởng bảo mật, chuyển giao trách nhiệm pháp lý và tiền cọc chưa gọi `IAuditRecorder.ExecuteWithAuditAsync`.
- **Hậu quả nếu không sửa:** Khi có khiếu nại mất tài khoản, tranh chấp tình trạng bàn giao xe, ai đã hủy đơn hoặc ai kích hoạt đóng băng cọc, đội vận hành/admin không có lịch sử đầy đủ trong `audit_log_entries` để truy vết.
- **Kết quả mong đợi:** Gắn `IAuditRecorder.ExecuteWithAuditAsync` cho các endpoint bảo mật, tài chính, bàn giao xe và tranh chấp nêu trên (với `reset-password` chưa đăng nhập thì ghi theo `userId` vừa resolve được).

---

### `AUD-06`: Dead code `IAuditedAction` / `AuditedAction`
- **Mức độ ưu tiên:** `P3 — Thấp (Low)`
- **Module:** `Audit`
- **Module liên quan:** Không
- **Vị trí code:**
  - `be/src/Modules/Audit/CarRental.Modules.Audit.Contracts/IAuditedAction.cs`
  - `be/src/Modules/Audit/CarRental.Modules.Audit.Contracts/AuditedAction.cs`
  - `be/src/Modules/Audit/CarRental.Modules.Audit.Contracts/IAuditRecorder.cs:21-27`
  - `be/src/Modules/Audit/CarRental.Modules.Audit/Services/AuditRecorder.cs:42-62`
- **Mô tả lỗi:** `IAuditedAction`, `AuditedAction` và overload `IAuditRecorder.RecordAsync(IAuditedAction, ...)` không có bất kỳ caller nào trong production (chỉ xuất hiện ở 1 unit test).
- **Hậu quả nếu không sửa:** Làm phình API surface của `Audit.Contracts` và gây bối rối cho dev mới không biết nên dùng `ExecuteWithAuditAsync` hay `RecordAsync(IAuditedAction)`.
- **Kết quả mong đợi:** Gỡ bỏ overload không dùng (hoặc áp dụng thống nhất toàn dự án).
