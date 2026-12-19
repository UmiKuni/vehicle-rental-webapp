# Báo cáo lỗi — Module `Notifications`

- **Module chính:** `Notifications`
- **Các module / thành phần liên quan:** `Users`, `Bookings`, `Payments`, `Fleet`, `Support`, `Handover`, `Host (SignalR / Wolverine / CORS)`
- **Ngày kiểm tra:** `2026-12-19` (commit `6b0a935`)
- **Tổng số lỗi:** **7 lỗi** — `2 P0 (Khẩn cấp)` | `1 P1 (Cao)` | `3 P2 (Trung bình)` | `1 P3 (Thấp)`

---

## Bảng tóm tắt nhanh

| ID | Ưu tiên | Lỗi | Module liên quan | Vị trí chính |
|---|---|---|---|---|
| `NTF-01` | **P0** | Không có REST API hộp thư InApp & thiếu cột `IsRead`/`ReadAt` | `Notifications`, `Host (CarRental.Api)` | `Notification.cs:8-19`, `SignalRNotificationDeliveryProvider.cs:8-12` |
| `NTF-02` | **P0** | Consumer đa kênh gửi `Email` trước `InApp` và ném exception → nghẽn `InApp` & mất hẳn thông báo Owner | `Notifications`, `Support`, `Payments`, `Bookings`, `Host (Wolverine)` | `TicketResolvedConsumer.cs:27-54` (+ 9 consumer khác) |
| `NTF-03` | **P1** | Nuốt `ex.Message` gốc, Twilio bỏ qua timeout, `LastError` thiếu cắt ngắn 1000 ký tự | `Notifications` | `NotificationDeliveryService.cs:58-66`, `TwilioSmsDeliveryProvider.cs:83-86` |
| `NTF-04` | **P2** | Gọi thừa `IUsersApi.GetContactAsync` cho mọi thông báo `InApp` | `Notifications`, `Users` | `NotificationDeliveryService.cs:46-50` |
| `NTF-05` | **P2** | `BookingCancelledConsumer` bỏ qua `OwnerId`; thiếu consumer cho `TicketOpened`, `BookingCompleted`, `HandoverConfirmed` | `Notifications`, `Bookings`, `Support`, `Handover` | `BookingCancelledConsumer.cs:12-28` |
| `NTF-06` | **P2** | Hardcode subject email, transactional email im lặng khi thiếu SMTP, `Push` là logging stub | `Notifications`, `Users` | `SmtpEmailDeliveryProvider.cs:33`, `SmtpTransactionalEmailSender.cs:16-24` |
| `NTF-07` | **P3** | CORS `AllowAnyOrigin()` ở Dev xung đột với SignalR negotiate có credentials | `Notifications`, `Host (CORS)` | `Program.cs:66-74, 93-97` |

---

## Chi tiết từng lỗi

### `NTF-01`: Không có bất kỳ REST API hộp thư InApp nào & thiếu `IsRead`/`ReadAt`
- **Mức độ ưu tiên:** `P0 — Khẩn cấp (Critical)`
- **Module:** `Notifications`
- **Module liên quan:** `Host (CarRental.Api / Program.cs)`
- **Vị trí code:**
  - `be/src/Modules/Notifications/CarRental.Modules.Notifications/Entities/Notification.cs:8-19`
  - `be/src/Modules/Notifications/CarRental.Modules.Notifications/Services/SignalRNotificationDeliveryProvider.cs:8-12`
  - `be/src/Modules/Notifications/CarRental.Modules.Notifications/Endpoints/` (chỉ có `.gitkeep`)
  - `be/src/Host/CarRental.Api/Program.cs:140-152` (chưa map endpoints)
- **Mô tả lỗi:** `SignalRNotificationDeliveryProvider` bỏ qua việc gửi realtime cho user đang offline với giả định *"thông báo vẫn được lưu trong DB để đọc lại"*. Nhưng thực tế entity `Notification` không có cột `IsRead`/`ReadAt` và module không có bất kỳ HTTP endpoint nào để xem danh sách thông báo, đếm chưa đọc, hay đánh dấu đã đọc.
- **Hậu quả nếu không sửa:**
  - **Mọi thông báo InApp gửi khi user offline/đóng tab/đang đổi mạng đều mất vĩnh viễn về mặt trải nghiệm** — người dùng đăng nhập lại không có cách nào tải lại lịch sử thông báo từ server (FE hiện phải giữ tạm tối đa 100 item ở `localStorage`, đổi máy/xóa cache là mất trắng).
- **Kết quả mong đợi:**
  - Thêm `IsRead`, `ReadAt` vào `Notification` (có migration).
  - Thêm `NotificationsEndpoints` (`GET /api/notifications`, `GET /api/notifications/unread-count`, `PUT /api/notifications/{id}/read`, `PUT /api/notifications/read-all`) kiểm tra chặt `notification.UserId == callerId` (chống IDOR) và map vào `Program.cs`.

---

### `NTF-02`: Consumer đa kênh gửi `Email` trước `InApp` và ném exception khi lỗi
- **Mức độ ưu tiên:** `P0 — Khẩn cấp (Critical)`
- **Module:** `Notifications`
- **Module liên quan:** `Host (Wolverine)`, `Support`, `Payments`, `Bookings`, `Fleet`
- **Vị trí code:**
  - `be/src/Modules/Notifications/CarRental.Modules.Notifications/EventHandlers/TicketResolvedConsumer.cs:27-54`
  - Cùng pattern tại: `PaymentSucceededConsumer.cs:25-45`, `BookingConfirmedConsumer.cs:25-38`, `BookingCancelledConsumer.cs:14-27`, `BookingRejectedConsumer.cs:25-38`, `BookingExpiredConsumer.cs:25-38`, `LatePaymentReceivedConsumer.cs:36-50`, `PaymentFailedConsumer.cs:25-38`, `PaymentRefundedConsumer.cs:29-43`, `VehicleUnpublishedConsumer.cs:14-27`
  - `be/src/Host/CarRental.Api/Extensions/WolverineExtensions.cs:96-100` (retry 3 lần = 4 lần chạy tổng cộng)
- **Mô tả lỗi:** Các consumer gửi tuần tự `Email` trước rồi mới gửi `InApp`, đồng thời để lỗi SMTP văng exception cho Wolverine retry toàn bộ message.
- **Hậu quả nếu không sửa:**
  - Khi SMTP chưa cấu hình hoặc bị downtime:
    - Ở **tất cả** consumer đa kênh, thông báo `InApp` bị trễ ~6.2 giây (chờ Email fail hết 3 lần retry mới sang lần chạy thứ 4 để bỏ qua Email đã `Failed`).
    - Riêng ở **`TicketResolvedConsumer`**: 3 lần retry đầu chết ở Customer Email; lần thứ 4 bỏ qua Customer Email, gửi Customer InApp, rồi đụng **Owner Email** → ném exception → **hết sạch retry và bị đẩy sang DLQ**. **Chủ xe mất hoàn toàn cả Email lẫn InApp** khi tranh chấp được giải quyết!
- **Kết quả mong đợi:**
  - Tách độc lập việc gửi theo từng kênh/từng người nhận (ưu tiên gửi `InApp` trước và bắt/cô lập lỗi từng kênh, hoặc tách command riêng cho từng kênh/người nhận qua Wolverine).

---

### `NTF-03`: Nuốt `ex.Message` gốc, Twilio bỏ qua timeout và thiếu cắt ngắn `LastError`
- **Mức độ ưu tiên:** `P1 — Cao (High)`
- **Module:** `Notifications`
- **Module liên quan:** Không
- **Vị trí code:**
  - `be/src/Modules/Notifications/CarRental.Modules.Notifications/Services/NotificationDeliveryService.cs:58-66`
  - `be/src/Modules/Notifications/CarRental.Modules.Notifications/Services/TwilioSmsDeliveryProvider.cs:83-86`
  - `be/src/Modules/Notifications/CarRental.Modules.Notifications/Entities/Notification.cs:76-90`
  - `be/src/Modules/Notifications/CarRental.Modules.Notifications/Data/Configurations/NotificationConfiguration.cs:46`
- **Mô tả lỗi:**
  - `catch (NotificationDeliveryException)` bỏ qua biến exception và ghi cứng `"Notification delivery failed."`.
  - `TwilioSmsDeliveryProvider` rethrow mọi `OperationCanceledException` mà không kiểm tra `ct.IsCancellationRequested`, làm `HttpClient` timeout (`TaskCanceledException`) đi trượt khỏi handler `NotificationDeliveryException`.
  - `Notification.MarkFailed` không cắt ngắn `LastError` theo giới hạn DB `1000` ký tự.
- **Hậu quả nếu không sửa:**
  - Rất khó debug sự cố gửi thông báo vì DB chỉ lưu mỗi câu chung chung thay vì lỗi thật (SMTP chưa config, địa chỉ email sai, Twilio HTTP 400...).
  - SMS bị timeout không bao giờ tăng `Attempts` hay ghi `LastError`, kẹt ở `Pending` (`Attempts = 0`).
  - Khi đưa thông điệp lỗi thật dài >1000 ký tự sẽ nổ lỗi PostgreSQL `22001` khi lưu.
- **Kết quả mong đợi:** Lưu `ex.Message` (cắt tối đa `1000` ký tự trong `Notification.MarkFailed`) và bắt `catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)` ở `TwilioSmsDeliveryProvider`.

---

### `NTF-04`: Gọi thừa `IUsersApi.GetContactAsync` cho thông báo `InApp`
- **Mức độ ưu tiên:** `P2 — Trung bình (Medium)`
- **Module:** `Notifications`
- **Module liên quan:** `Users`
- **Vị trí code:**
  - `be/src/Modules/Notifications/CarRental.Modules.Notifications/Services/NotificationDeliveryService.cs:46-50`
  - `be/src/Modules/Notifications/CarRental.Modules.Notifications/Services/SignalRNotificationDeliveryProvider.cs:16-33`
- **Mô tả lỗi:** `SignalRNotificationDeliveryProvider` không sử dụng `UserContactDto`, nhưng `NotificationDeliveryService` vẫn gọi `_usersApi.GetContactAsync` cho mọi thông báo `InApp`.
- **Hậu quả nếu không sửa:** Tốn thêm 1 round-trip DB chéo module không cần thiết cho mỗi thông báo `InApp`, đồng thời tạo thêm điểm lỗi phụ thuộc sang `Users` (nếu `Users` lỗi/thiếu contact, thông báo realtime cũng hỏng theo).
- **Kết quả mong đợi:** Chỉ gọi `IUsersApi.GetContactAsync` khi kênh gửi cần email/SĐT (`Email`, `SMS`).

---

### `NTF-05`: `BookingCancelledConsumer` bỏ qua `OwnerId` & thiếu consumer cho 3 sự kiện quan trọng
- **Mức độ ưu tiên:** `P2 — Trung bình (Medium)`
- **Module:** `Notifications`
- **Module liên quan:** `Bookings`, `Support`, `Handover`
- **Vị trí code:**
  - `be/src/Modules/Notifications/CarRental.Modules.Notifications/EventHandlers/BookingCancelledConsumer.cs:12-28`
  - `be/src/Modules/Bookings/CarRental.Modules.Bookings.Contracts/Events/BookingCancelled.cs:15-16`
- **Mô tả lỗi:** `BookingCancelledConsumer` chỉ gửi thông báo cho `CustomerId`, bỏ quên `OwnerId` (dù event đã mang sẵn `OwnerId` và `CancelledBy`). Chưa có consumer cho `TicketOpened`, `BookingCompleted`, và `HandoverConfirmed`.
- **Hậu quả nếu không sửa:**
  - Khách hủy đơn xong chủ xe không nhận được bất kỳ thông báo nào để giải phóng kế hoạch giao xe.
  - Khi mở tranh chấp, hoàn tất chuyến hoặc xác nhận bàn giao xe, các bên liên quan không nhận được cập nhật.
- **Kết quả mong đợi:** Gửi thông báo cho `OwnerId` (khi `OwnerId != Guid.Empty`) ở `BookingCancelledConsumer`, và bổ sung consumer cho `TicketOpened`, `BookingCompleted`, `HandoverConfirmed`.

---

### `NTF-06`: Hardcode tiêu đề email, transactional email bỏ qua âm thầm & `Push` mới là stub
- **Mức độ ưu tiên:** `P2 — Trung bình (Medium)`
- **Module:** `Notifications`
- **Module liên quan:** `Users` (email xác thực / đặt lại mật khẩu)
- **Vị trí code:**
  - `be/src/Modules/Notifications/CarRental.Modules.Notifications/Services/SmtpEmailDeliveryProvider.cs:33`
  - `be/src/Modules/Notifications/CarRental.Modules.Notifications/Services/SmtpTransactionalEmailSender.cs:16-24`
  - `be/src/Modules/Notifications/CarRental.Modules.Notifications/Services/ExternalNotificationDeliveryProvider.cs:21`
- **Mô tả lỗi:** Mọi email đều dùng chung subject cứng `"CarRental notification: Email"`. `SmtpTransactionalEmailSender` âm thầm skip (không báo lỗi, không ghi DB) khi SMTP chưa cấu hình. Kênh `Push` chỉ ghi log (`LoggingNotificationDeliveryProvider`). *(Lưu ý: `IsBodyHtml = false` nên không bị HTML/XSS injection.)*
- **Hậu quả nếu không sửa:** Email trông thiếu chuyên nghiệp và dễ bị gom vào spam; ở môi trường cấu hình sai SMTP, user nhấn quên mật khẩu/xác thực email thấy API báo `200` nhưng không bao giờ nhận email và admin không thấy lỗi.
- **Kết quả mong đợi:** Bổ sung trường `Subject` (hoặc template key) cho `Notification`; log warning/báo lỗi rõ hoặc lưu DB với transactional email ngoài Development; tích hợp push provider thật hoặc tạm ẩn `Push`.

---

### `NTF-07`: CORS `AllowAnyOrigin()` ở Development xung đột với SignalR
- **Mức độ ưu tiên:** `P3 — Thấp (Low)`
- **Module:** `Notifications`
- **Module liên quan:** `Host (CORS)`
- **Vị trí code:** `be/src/Host/CarRental.Api/Program.cs:66-74, 93-97`
- **Mô tả lỗi:** Khi `Cors:AllowedOrigins` rỗng ở Development, API bật `AllowAnyOrigin()` (`Access-Control-Allow-Origin: *`), vốn bị trình duyệt chặn khi SignalR gửi negotiate mặc định kèm `withCredentials: true`.
- **Hậu quả nếu không sửa:** Dev chạy FE local khác port dễ gặp lỗi CORS khi kết nối `/hubs/notifications` dù các REST API khác vẫn chạy bình thường.
- **Kết quả mong đợi:** Cấu hình rõ danh sách origin dev kèm `AllowCredentials()` (hoặc ghi chú bắt buộc set `Cors:AllowedOrigins`).
