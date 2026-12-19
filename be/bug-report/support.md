# Báo cáo lỗi — Module `Support`

- **Module chính:** `Support`
- **Các module / thành phần liên quan:** `Payments`, `Bookings`, `Notifications`, `Audit`, `Host (Storage)`
- **Ngày kiểm tra:** `2026-12-19` (commit `6b0a935`)
- **Tổng số lỗi:** **7 lỗi** — `1 P0 (Khẩn cấp)` | `3 P1 (Cao)` | `2 P2 (Trung bình)` | `1 P3 (Thấp)`

---

## Bảng tóm tắt nhanh

| ID | Ưu tiên | Lỗi | Module liên quan | Vị trí chính |
|---|---|---|---|---|
| `SUP-01` | **P0** | Gọi `FreezeDepositAsync` / `SettleDepositAsync` sang `Payments` **trước khi** validate domain | `Support`, `Payments` | `SupportApiService.cs:45-60, 165-181` |
| `SUP-02` | **P1** | Chặn mở/giải quyết ticket với đơn không có cọc (`0 VND`), chưa thanh toán hoặc đã giải phóng cọc | `Support`, `Payments` | `SupportApiService.cs:45-47, 165-170` |
| `SUP-03` | **P1** | Tắt `xmin` OCC trên `SupportTicket` + migration rỗng `TestSupportVersionMapping` | `Support`, `Payments` | `SupportTicketConfiguration.cs:57-61` |
| `SUP-04` | **P1** | `GET /api/support/tickets` chỉ lọc `ReporterId == userId` → Admin & bên bị khiếu nại không thấy ticket | `Support`, `Bookings` | `SupportApiService.cs:64-89`, `SupportEndpoints.cs:31-38` |
| `SUP-05` | **P2** | Thiếu max-length (`Content`/`AttachmentKey`/`ResolutionNote`), `AttachmentKey` chưa validate, thiếu audit `POST /tickets` | `Support`, `Audit`, `Host (Storage)` | `SupportTicket.cs:64-65, 105-106, 148-149`, `SupportEndpoints.cs:20` |
| `SUP-06` | **P2** | Sự kiện `TicketOpened` không có consumer nào xử lý | `Support`, `Notifications` | `SupportTicket.cs:75-80`, `TicketOpened.cs` |
| `SUP-07` | **P3** | Audit ghi `"UnderReview"` thay vì `"InProgress"`; `AutoInclude(Messages)` khi query danh sách | `Support`, `Audit` | `SupportEndpoints.cs:80`, `SupportTicketConfiguration.cs:68` |

---

## Chi tiết từng lỗi

### `SUP-01`: Gọi `FreezeDepositAsync` / `SettleDepositAsync` trước khi validate domain
- **Mức độ ưu tiên:** `P0 — Khẩn cấp (Critical)`
- **Module:** `Support`
- **Module liên quan:** `Payments` (`IPaymentsApi.FreezeDepositAsync`, `SettleDepositAsync`)
- **Vị trí code:**
  - `be/src/Modules/Support/CarRental.Modules.Support/Services/SupportApiService.cs:45-60, 165-181` (`OpenAsync`, `ResolveAsync`)
  - `be/src/Modules/Payments/CarRental.Modules.Payments/Services/PaymentsApiService.cs:555-581`
- **Mô tả lỗi:**
  - `OpenAsync` gọi `_paymentsApi.FreezeDepositAsync(...)` (commit ngay vào DB `Payments`) **trước** khi `SupportTicket.Open(...)` kiểm tra `request.Message` và lưu `SupportDbContext`.
  - `ResolveAsync` gọi `_paymentsApi.SettleDepositAsync(...)` (commit ngay vào DB `Payments`) **trước** khi `ticket.Resolve(...)` kiểm tra `ticket.Status != Resolved`, `request.Note`, hay `adminId`.
- **Hậu quả nếu không sửa:**
  - **Đóng băng tiền cọc oan:** Gửi `POST /api/support/tickets` với `Message` rỗng vẫn **đóng băng vĩnh viễn tiền cọc** của khách dù không có ticket nào được tạo!
  - **Ticket kẹt vĩnh viễn không thể đóng:** Admin gửi `PUT /resolve` thiếu `Note` sẽ nhận lỗi `400 support.missing_resolution_note`, nhưng tiền cọc ở `Payments` đã bị quyết toán mất rồi. Mọi lần gọi lại sau đó đều thất bại ở `SettleDepositAsync` vì cọc không còn ở trạng thái `Frozen/Held`.
- **Kết quả mong đợi:**
  - Validate toàn bộ dữ liệu và thực thi transition trên `SupportTicket` **trước** khi gọi `IPaymentsApi` (hoặc điều phối bằng event/saga `TicketOpened` → freeze, `TicketResolved` → settle kèm rollback/compensation nếu lỗi).

---

### `SUP-02`: Chặn hoàn toàn đơn không có cọc (`0 VND`), chưa thanh toán hoặc đã giải phóng cọc
- **Mức độ ưu tiên:** `P1 — Cao (High)`
- **Module:** `Support`
- **Module liên quan:** `Payments`
- **Vị trí code:**
  - `be/src/Modules/Support/CarRental.Modules.Support/Services/SupportApiService.cs:45-47, 165-170`
  - `be/src/Modules/Payments/CarRental.Modules.Payments/Services/PaymentsApiService.cs:555-581`
- **Mô tả lỗi:** Cả `OpenAsync` lẫn `ResolveAsync` đều bắt buộc `FreezeDepositAsync` / `SettleDepositAsync` phải thành công. Với đơn đặt cọc `0 VND` (không có row `Deposit`), chưa thanh toán, hoặc cọc đã được auto-release sau 48h, `Payments` trả `404 payment.deposit_not_found`.
- **Hậu quả nếu không sửa:** Người dùng hoàn toàn không thể gửi khiếu nại/yêu cầu hỗ trợ cho các đơn không có cọc, đơn hủy, hoặc các sự cố phát sinh sau 48h kể từ khi trả xe (ví dụ phạt nguội).
- **Kết quả mong đợi:** Kiểm tra trước xem đơn có bản ghi cọc đang active (`Held`/`Frozen`) hay không; nếu không có thì vẫn cho phép mở và giải quyết ticket bình thường (bỏ qua bước freeze/settle cọc).

---

### `SUP-03`: Tắt `xmin` Optimistic Concurrency trên `SupportTicket`
- **Mức độ ưu tiên:** `P1 — Cao (High)`
- **Module:** `Support`
- **Module liên quan:** `Payments` (có thể quyết toán cọc sai khi race)
- **Vị trí code:**
  - `be/src/Modules/Support/CarRental.Modules.Support/Data/Configurations/SupportTicketConfiguration.cs:57-61`
  - `be/src/Modules/Support/CarRental.Modules.Support/Data/Migrations/20261110152003_TestSupportVersionMapping.cs`
- **Mô tả lỗi:** `builder.Property(t => t.Version).ValueGeneratedOnAddOrUpdate().IsConcurrencyToken(false)` tắt kiểm tra `xmin`. Ngoài ra còn sót migration thử nghiệm rỗng `20261110152003_TestSupportVersionMapping.cs`.
- **Hậu quả nếu không sửa:** Hai Admin cùng nhấn `Resolve` (hoặc một người `StartReview`, một người `Resolve`) đồng thời sẽ đều vượt qua check trạng thái trong RAM, dẫn đến race condition khi quyết toán cọc và ghi đè kết quả phán quyết của nhau âm thầm.
- **Kết quả mong đợi:** Bật lại `.IsRowVersion()` / `.IsConcurrencyToken(true)` cho `SupportTicket.Version` (`TicketMessage.Id` đã có `.ValueGeneratedNever()`), và bắt `DbUpdateConcurrencyException` trả `409 Conflict`.

---

### `SUP-04`: `GET /api/support/tickets` chỉ lọc `ReporterId == userId`
- **Mức độ ưu tiên:** `P1 — Cao (High)`
- **Module:** `Support`
- **Module liên quan:** `Bookings` (kiểm tra người tham gia đơn)
- **Vị trí code:**
  - `be/src/Modules/Support/CarRental.Modules.Support/Services/SupportApiService.cs:64-89` (`GetMyTicketsAsync`)
  - `be/src/Modules/Support/CarRental.Modules.Support/Endpoints/SupportEndpoints.cs:31-38`
- **Mô tả lỗi:** `GET /api/support/tickets` chỉ query `.Where(item => item.ReporterId == userId)`. Không có endpoint listing nào cho Admin.
- **Hậu quả nếu không sửa:**
  - **Admin hoàn toàn không xem được hàng đợi ticket** qua API (chỉ biết mở khi có sẵn UUID ticket từ ngoài hệ thống).
  - Khi khách thuê mở tranh chấp, chủ xe (dù có quyền xem/nhắn tin qua `GET /{ticketId}` và `POST /{ticketId}/messages`) **không thấy ticket hiện trong danh sách của mình**, dễ bỏ lỡ phản hồi và bị xử thua tranh chấp.
- **Kết quả mong đợi:** Bổ sung endpoint hàng đợi cho Admin (ví dụ `GET /api/support/admin/tickets?status=...&page=...`) và mở rộng `GetMyTicketsAsync` trả cả ticket mà user là bên còn lại của đơn thuê (lưu `CounterpartyId` hoặc truy vấn danh sách `BookingId` của user).

---

### `SUP-05`: Thiếu kiểm tra độ dài tối đa, `AttachmentKey` chưa validate & thiếu audit `POST /tickets`
- **Mức độ ưu tiên:** `P2 — Trung bình (Medium)`
- **Module:** `Support`
- **Module liên quan:** `Audit`, `Host (Storage / Cloudinary)`
- **Vị trí code:**
  - `be/src/Modules/Support/CarRental.Modules.Support/Entities/SupportTicket.cs:64-65, 105-106, 148-149`
  - `be/src/Modules/Support/CarRental.Modules.Support/Data/Configurations/TicketMessageConfiguration.cs:29-36`
  - `be/src/Modules/Support/CarRental.Modules.Support/Data/Configurations/SupportTicketConfiguration.cs:39-41`
  - `be/src/Modules/Support/CarRental.Modules.Support/Endpoints/SupportEndpoints.cs:20`
- **Mô tả lỗi:**
  - DB giới hạn `content varchar(4000)`, `attachment_key varchar(500)`, `resolution_note varchar(2000)` nhưng domain không kiểm tra độ dài.
  - `AttachmentKey` là chuỗi tùy ý từ client, không có endpoint upload bằng chứng riêng qua `IImageStorage`.
  - `POST /api/support/tickets` (thao tác đóng băng tiền cọc!) chưa ghi audit log.
- **Hậu quả nếu không sửa:** Nhập vượt độ dài gây `DbUpdateException` (HTTP `500`); client có thể truyền chuỗi/key giả mạo làm bằng chứng; thiếu dấu vết audit ai là người mở khiếu nại gây đóng băng cọc.
- **Kết quả mong đợi:** Validate max-length trả `400`, thêm endpoint upload file bằng chứng qua `IImageStorage` (trả về key đã validate), và gắn `IAuditRecorder` cho `POST /api/support/tickets`.

---

### `SUP-06`: Sự kiện `TicketOpened` không có consumer nào xử lý
- **Mức độ ưu tiên:** `P2 — Trung bình (Medium)`
- **Module:** `Support`
- **Module liên quan:** `Notifications`
- **Vị trí code:**
  - `be/src/Modules/Support/CarRental.Modules.Support/Entities/SupportTicket.cs:75-80`
  - `be/src/Modules/Support/CarRental.Modules.Support.Contracts/Events/TicketOpened.cs`
- **Mô tả lỗi:** `TicketOpened` được raise và publish nhưng không có module nào subscribe/consume.
- **Hậu quả nếu không sửa:** Khi có tranh chấp mới mở (và cọc đã bị đóng băng), cả bên còn lại của đơn thuê lẫn Admin đều không nhận được bất kỳ thông báo nào.
- **Kết quả mong đợi:** Bổ sung `TicketOpenedConsumer` bên `Notifications` để thông báo cho counterparty và kênh cảnh báo Admin.

---

### `SUP-07`: Audit ghi sai trạng thái `"UnderReview"` & `AutoInclude(Messages)` khi query danh sách
- **Mức độ ưu tiên:** `P3 — Thấp (Low)`
- **Module:** `Support`
- **Module liên quan:** `Audit`
- **Vị trí code:**
  - `be/src/Modules/Support/CarRental.Modules.Support/Endpoints/SupportEndpoints.cs:80`
  - `be/src/Modules/Support/CarRental.Modules.Support/Data/Configurations/SupportTicketConfiguration.cs:68`
- **Mô tả lỗi:** `StartReviewTicket` ghi audit `Status = "UnderReview"` trong khi enum thực tế là `TicketStatus.InProgress` (`"InProgress"`). `builder.Navigation(t => t.Messages).AutoInclude()` tự động kéo toàn bộ tin nhắn cho mọi ticket ngay cả ở query danh sách có phân trang.
- **Hậu quả nếu không sửa:** Truy vấn log audit theo trạng thái `"InProgress"` bị thiếu; API danh sách ticket chậm dần và tốn RAM khi các cuộc hội thoại tranh chấp dài.
- **Kết quả mong đợi:** Ghi `Status = TicketStatus.InProgress.ToString()`; dùng `.IgnoreAutoIncludes()` (hoặc projection summary DTO) ở `GetMyTicketsAsync`.
