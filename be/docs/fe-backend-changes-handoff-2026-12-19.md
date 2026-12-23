# Tài liệu Bàn giao cho Team Frontend: Thay đổi Dữ liệu API & Quy tắc Nghiệp vụ

Tài liệu này chỉ liệt kê các thay đổi ảnh hưởng trực tiếp tới **dữ liệu gửi/nhận qua API** (validate, trường dữ liệu, mã lỗi/HTTP status) và **quy tắc nghiệp vụ** phía Backend mà Frontend cần cập nhật tương ứng.

---

## 1. Lịch xe (Availability Calendar)

**Endpoint:** `GET /api/availability/vehicles/{vehicleId}/calendar`

- **Giới hạn khoảng ngày truy vấn:**
  - Nếu không truyền `from`/`to`: mặc định backend lấy **90 ngày** (`now` → `now + 90 ngày`, hoặc `to - 90 ngày` → `to`, hoặc `from` → `from + 90 ngày`).
  - Khoảng cách giữa `from` và `to` tối đa **180 ngày**. Nếu vượt quá → trả về HTTP **`400`**, `errorCode: "availability.range_too_large"`.
- **Ẩn thông tin riêng tư với người xem không phải Chủ xe / Admin:**
  - Khi người gọi là khách vãng lai hoặc user không phải chủ xe / không phải `Admin`, các trường sau sẽ trả về **`null`**:
    - `expiresAt`
    - `bookingId`
    - `reason`
  - FE cần xử lý an toàn giá trị `null` khi hiển thị lịch xe công khai hoặc ở phía người thuê.
- **Ràng buộc khi khóa lịch xe:**
  - Không cho khóa khoảng thời gian đã kết thúc ở quá khứ (`end <= now`) → `errorCode: "availability.past_date"`.
  - `reason` tối đa **500 ký tự** → `errorCode: "availability.reason_too_long"`.

---

## 2. Giao / Nhận xe (Handover)

**Endpoints:** `/api/handovers/...`

- **Khóa chỉnh sửa ngay sau khi có 1 bên ký/xác nhận:**
  - Trước đây: còn sửa được khi trạng thái là `Draft`.
  - **Mới:** chỉ cần **1 trong 2 bên** đã xác nhận (`confirmedByCustomerAt` hoặc `confirmedByOwnerAt` có giá trị) là biên bản bị khóa chỉnh sửa ngay cả khi vẫn ở trạng thái `Draft`. Gọi sửa/upload ảnh sau thời điểm này sẽ trả về `errorCode: "handover.immutable"`.
  - **Lưu ý FE:** khóa toàn bộ nút chỉnh sửa, upload và chụp lại ảnh ngay khi có 1 bên xác nhận.
- **Ràng buộc dữ liệu tình trạng xe, chữ ký & upload ảnh:**
  - Odometer khi trả xe được kiểm tra ngay ở bước cập nhật tình trạng xe (`UpdateCondition`); nếu nhỏ hơn lúc nhận xe → trả về `errorCode: "handover.odometer_decreased"`.
  - `damageNote` tối đa **1000 ký tự** → `errorCode: "handover.damage_note_too_long"`.
  - `signatureToken` tối đa **256 ký tự** → `errorCode: "handover.signature_token_too_long"`.
  - `storageKey` (`UploadHandoverPhotoRequest`): tối đa **500 ký tự**, không chứa khoảng trắng hoặc `?`, `#`, `%`, và phải bắt đầu bằng `handover/{bookingId không dấu gạch ngang}/`. Sai định dạng → `errorCode: "handover.invalid_photo"`.
  - `fileHash`: bắt buộc là chuỗi **SHA-256 hex đủ 64 ký tự** (backend tự chuyển về chữ thường). Thiếu hoặc sai → `errorCode: "handover.missing_hash"`.
  - Khi chụp lại cùng 1 góc xe, URL ảnh cũ của góc đó sẽ mất hiệu lực ngay sau khi lưu thành công.
- **Xử lý xung đột đồng thời:**
  - Upload/thay ảnh cùng 1 góc cùng lúc → HTTP **`409`**, `errorCode: "handover.concurrent_photo_upload"` (cho phép người dùng thử lại).
  - Xác nhận đồng thời → HTTP **`409`**, `errorCode: "handover.concurrent_confirmation"` hoặc `errorCode: "handover.already_confirmed"`.
- **Quy tắc tính phí vượt km (Over-km) & phí trả xe trễ (LateReturnFee):**
  - Mức giới hạn km/ngày và đơn giá vượt km được **chốt tại thời điểm tạo đơn/biên bản** — chủ xe đổi bảng giá sau đó sẽ không làm thay đổi phí vượt km của chuyến đang diễn ra.
  - Trả xe trễ quá **30 phút** so với `endTime` sẽ tự động tính phụ phí trả xe trễ theo giờ (`LateReturnFee`), cố gắng khấu trừ vào cọc và gửi thông báo.
  - Khi xác nhận trả xe có phát sinh phí vượt km (`> 0`) hoặc phí trả xe trễ (`> 0`), hệ thống tự động cố gắng trừ vào tiền cọc đang giữ (nếu trừ cọc thất bại vẫn cho phép hoàn tất xác nhận trả xe). Tiền cọc sau khi ghi nhận khấu trừ vẫn giữ trạng thái `Held` cho tới khi hết cửa sổ tranh chấp 48 giờ hoặc được giải phóng / quyết toán.

---

## 3. Báo giá & Bảng giá (Pricing)

- **Quy tắc chọn giá theo giờ vs theo ngày:**
  - Trước đây: có `hourlyRate` là luôn tính theo giờ.
  - **Mới:** chỉ áp dụng `hourlyRate` khi **thời gian thuê < 24 giờ** **và** **tổng tiền theo giờ rẻ hơn giá 1 ngày**. Các chuyến **≥ 24 giờ** luôn tính theo ngày.
- **Quy tắc tính số ngày thuê (đồng bộ với Handover):**
  - Tính theo từng **block 24 giờ** làm tròn lên: `billableDays = max(1, ceil(tổng_số_giờ / 24))`.
  - Phân loại ngày thường / cuối tuần bắt đầu từ ngày nhận xe theo giờ Việt Nam (`UTC+7`) rồi cộng tiếp `billableDays` ngày.
  - FE nên lấy giá trả về từ API báo giá làm nguồn chính xác (hoặc cập nhật công thức ước tính tạm nếu có).
- **Ràng buộc & mã lỗi mới:**
  - Thời gian thuê tối đa **365 ngày**. Vượt quá → HTTP **`400`**, `errorCode: "pricing.period_too_long"`.
  - Tổng tiền vượt giới hạn hệ thống → HTTP **`400`**, `errorCode: "pricing.amount_overflow"`.
  - Cập nhật bảng giá cùng lúc cho 1 xe → HTTP **`409`**, `errorCode: "pricing.concurrent_modification"` (cho phép thử lại).

---

## 4. Đặt xe (Bookings)

**Endpoints:** `/api/bookings/...`

- **Loại bỏ trường không dùng trên `CreateBookingRequest`:**
  - Backend đã bỏ 2 trường `includeInsurance` và `notes` (đã ghi chú trong `fe/src/features/bookings/api/booking.api.ts`).
- **Giới hạn độ dài:**
  - `pickupLocation` tối đa **500 ký tự**.
  - `reason` (hủy / từ chối đơn) tối đa **450 ký tự**.
- **Phân quyền & dữ liệu trả về:**
  - `GET /api/bookings/{id}` yêu cầu tài khoản đã xác thực hoặc `Admin`.
  - `POST /api/bookings/{id}/admin-cancel` trả về `BookingCancellationResultDto` đầy đủ thông tin tiền đã trả, phí phạt và tiền hoàn.

---

## 5. Thanh toán & Tiền cọc (Payments)

- **Giới hạn thời gian khởi tạo thanh toán Stripe:**
  - Thanh toán Stripe bị từ chối khi thời gian còn lại trước mốc cắt thanh toán (`paymentDeadline - 5 phút`) nhỏ hơn **30 phút** → HTTP **`400`**, `errorCode: "payment.stripe_deadline_too_short"`.
- **Hoàn tiền thủ công (`RefundPayment`):**
  - Bị giới hạn trong phần **tiền thuê** còn lại khi tiền cọc vẫn ở trạng thái `Held`; phần tiền cọc được hoàn tự động qua cổng thanh toán khi giải phóng / quyết toán cọc.
  - `reason` khi hoàn tiền tối đa **500 ký tự** → `errorCode: "payment.refund_reason_too_long"`.
- **Webhook hợp nhất bị chặn khi chạy cổng thật:**
  - `POST /api/payments/webhook` trả về HTTP **`403 Forbidden`**, `errorCode: "payment.unified_webhook_disabled"` khi tắt chế độ mock gateway (chỉ chấp nhận webhook riêng từng cổng thanh toán).
- **Tiền cọc đang bị đóng băng (tranh chấp) & khấu trừ:**
  - Thao tác giải phóng hoặc khấu trừ trên tiền cọc đang đóng băng sẽ trả về lỗi cọc bị đóng băng (`PaymentsErrors.Frozen`).
  - Khấu trừ phí vượt km / trả xe trễ vào cọc vẫn giữ cọc ở trạng thái `Held` cho tới khi hết cửa sổ tranh chấp 48 giờ hoặc được giải phóng / quyết toán.

---

## 6. Báo cáo & Doanh thu (Reporting)

- **Doanh thu chỉ tính tiền thuê xe:**
  - Tiền **đặt cọc** không còn được cộng vào doanh thu hoặc trừ ra khi hoàn cọc.
  - Các khoản **hoàn tiền thanh toán trễ** (đơn đã hết hạn) không còn bị trừ vào doanh thu.
  - FE nên ghi chú rõ ở KPI/biểu đồ là doanh thu không bao gồm tiền cọc.
- **Doanh thu theo ngày có thể âm:**
  - Khi tổng hoàn tiền trong ngày lớn hơn tiền thanh toán mới, doanh thu ngày không còn bị ép về `0` mà trả về số âm.
  - FE cần đảm bảo biểu đồ, tooltip và formatter tiền tệ hiển thị số âm đúng (ví dụ `-500.000 ₫`).
- **Phân trang doanh thu chủ xe:**
  - `GET /api/reporting/owner/revenue` hỗ trợ thêm tham số phân trang tùy chọn `page` và `pageSize` (trả kèm `page`, `pageSize`, `totalPages`).
- **Tỷ lệ hủy đơn trên dashboard:**
  - `cancellationRatePercentage` trên dashboard tính theo cohort đơn tạo trong tháng.

---

## 7. File riêng tư, Health check & Lỗi hệ thống chung

- **Ảnh riêng tư (KYC, ảnh Handover):**
  - Không hỗ trợ tham số biến đổi/resize ảnh trên URL riêng tư; nếu yêu cầu sẽ trả về `errorCode: "storage.private_transform_not_supported"`. FE dùng trực tiếp `accessUrl` / `viewUrl` do API trả về.
- **Health check:**
  - Bổ sung `/health/live` và `/health/ready` (giữ nguyên alias `/health`).
- **Phản hồi lỗi chuẩn `application/problem+json`:**
  - Xung đột dữ liệu đồng thời → HTTP **`409`**, `errorCode: "concurrency.conflict"`.
  - Vi phạm nghiệp vụ phát sinh ngoài handler → HTTP **`400`**, `errorCode` theo lỗi nghiệp vụ (mặc định `"domain.error"`).
  - Vượt giới hạn request → HTTP **`429`**, `Content-Type: application/problem+json`, kèm header `Retry-After` và `errorCode: "rate_limit.exceeded"`.
  - Lỗi từ dịch vụ bên ngoài (cổng thanh toán / lưu trữ) → HTTP **`502 Bad Gateway`**.
  - Lỗi cấu hình nội bộ → HTTP **`500 Internal Server Error`**.

---

## 8. Danh sách cập nhật code cần làm phía Frontend

### Cần sửa code

- [x] **Lịch xe (`GET /api/availability/vehicles/{vehicleId}/calendar`):**
  - Giới hạn khoảng ngày `from`–`to` tối đa **180 ngày** trước khi gọi API và xử lý lỗi `availability.range_too_large` (`400`).
  - Xử lý an toàn `null` cho `expiresAt`, `bookingId`, `reason` ở màn hình công khai / người thuê.
  - Validate và xử lý lỗi khi khóa lịch ở quá khứ (`availability.past_date`) hoặc `reason` > 500 ký tự (`availability.reason_too_long`).
- [x] **Handover (`/api/handovers/...`):**
  - Cập nhật điều kiện khóa chỉnh sửa/upload/chụp lại ảnh: chỉ cho sửa khi `status === 'Draft' && !confirmedByCustomerAt && !confirmedByOwnerAt`.
  - Xử lý lỗi `handover.odometer_decreased` khi cập nhật tình trạng trả xe, `handover.damage_note_too_long` (> 1000 ký tự), `handover.signature_token_too_long` (> 256 ký tự).
  - Xử lý lỗi `409` `handover.concurrent_photo_upload` (cho phép thử lại), `handover.concurrent_confirmation`, và `handover.already_confirmed`.
  - Nếu có gửi upload bằng JSON metadata (thay vì `multipart/form-data`): đảm bảo `storageKey` bắt đầu bằng `handover/{bookingId không dấu gạch ngang}/` (≤ 500 ký tự, không khoảng trắng/`?`/`#`/`%`) và `fileHash` là chuỗi SHA-256 hex 64 ký tự.
- [x] **Đặt xe & Báo giá (Pricing / Bookings):**
  - Thêm validate giới hạn thời gian thuê tối đa **365 ngày** trên form đặt xe (`fe/src/features/vehicles/components/BookingModal.tsx`).
  - Hiển thị thông báo lỗi cụ thể khi `POST /pricing/quotes` trả về `pricing.period_too_long` hoặc `pricing.amount_overflow` (thay vì chỉ hiện `"Could not calculate the rental quote."`).
  - Xử lý HTTP `409` `pricing.concurrent_modification` khi lưu bảng giá xe (`fe/src/features/owner/pages/OwnerVehiclesPage.tsx`) với thông báo cho phép thử lại.
  - Validate độ dài `pickupLocation` ≤ 500 ký tự và `reason` (hủy / từ chối) ≤ 450 ký tự; bỏ gửi `includeInsurance`/`notes` khi dọn dẹp payload `CreateBookingRequest`.
  - Đọc `BookingCancellationResultDto` trả về từ `POST /api/bookings/{id}/admin-cancel`.
  - FE hiện chưa có luồng gọi `admin-cancel`; endpoint này chưa được tích hợp vào UI. Các luồng đặt xe/chủ xe hiện có đã được rà theo API.
- [x] **Thanh toán & Tiền cọc (Payments) — Stripe cutoff và PayPal capture đã được xử lý; không có UI hoàn tiền thủ công:**
  - Xử lý lỗi `400 payment.stripe_deadline_too_short` khi còn < 30 phút trước mốc cắt thanh toán (gợi ý người dùng chọn phương thức khác).
  - Giới hạn `reason` khi hoàn tiền thủ công ≤ 500 ký tự (`payment.refund_reason_too_long`) và hiển thị rõ giới hạn hoàn thủ công chỉ áp dụng cho phần tiền thuê khi cọc đang `Held`.
- [x] **Báo cáo & Doanh thu (Reporting — dashboard Admin):**
  - Đảm bảo biểu đồ, trục Y, tooltip và formatter tiền tệ hiển thị đúng **số âm** (doanh thu ngày không còn bị ép về `0`).
  - Cập nhật ghi chú/tooltip KPI: doanh thu chỉ tính tiền thuê xe (không bao gồm tiền cọc và hoàn tiền thanh toán trễ).
  - Tùy chọn tích hợp phân trang `page`/`pageSize` cho `GET /api/reporting/owner/revenue`.
- [x] **Ảnh riêng tư (KYC / Handover):**
  - Dùng trực tiếp `accessUrl` / `viewUrl` do API trả về, không gắn thêm tham số resize/transform ảnh.
- [x] **Ánh xạ mã lỗi chung (`problem+json`):**
  - Bổ sung message thân thiện cho: `concurrency.conflict` (`409`), `domain.error` (`400`), `rate_limit.exceeded` (`429`, tôn trọng header `Retry-After`), `storage.private_transform_not_supported` (`400`), lỗi cổng bên ngoài (`502`), lỗi cấu hình nội bộ (`500`).

### Không cần sửa code FE

- **Phí vượt km & phí trả xe trễ:** việc chốt mức giới hạn/đơn giá theo đơn, tính `LateReturnFee` khi trả trễ > 30 phút, và tự động khấu trừ vào cọc (giữ `Held` tới khi hết 48h tranh chấp hoặc giải phóng / quyết toán) do backend tự xử lý (chỉ cần thêm ghi chú giải thích trên UI nếu muốn).
- **Quy tắc giá theo giờ vs theo ngày:** hiện màn chủ xe đang gửi `hourlyRate: null` và form đặt xe chỉ gửi ngày (`T00:00:00`), công thức tính `totalDays` hiện tại trên FE đã khớp block 24 giờ. Chỉ cần cập nhật nếu sau này bổ sung nhập `hourlyRate` hoặc chọn giờ nhận/trả xe.
- **Tỷ lệ hủy đơn theo cohort tháng:** backend tự tính trên `cancellationRatePercentage`, FE chỉ hiển thị giá trị trả về.
- **Health check (`/health/live`, `/health/ready`):** phục vụ hạ tầng / Kubernetes / giám sát; alias `/health` vẫn được giữ nguyên.
- **Webhook hợp nhất (`403 payment.unified_webhook_disabled`):** chỉ ảnh hưởng script/công cụ test QA khi chạy cổng thanh toán thật.
