# Báo cáo lỗi — Module `Reviews`

- **Module chính:** `Reviews`
- **Các module / thành phần liên quan:** `Bookings`, `Search`, `Audit`, `Host (Wolverine)`
- **Ngày kiểm tra:** `2026-12-19` (commit `6b0a935`)
- **Tổng số lỗi:** **6 lỗi** — `1 P0 (Khẩn cấp)` | `1 P1 (Cao)` | `3 P2 (Trung bình)` | `1 P3 (Thấp)`

---

## Bảng tóm tắt nhanh

| ID | Ưu tiên | Lỗi | Module liên quan | Vị trí chính |
|---|---|---|---|---|
| `REV-01` | **P0** | `BookingCompletedHandler` là `internal`, không được Wolverine phát hiện → không tạo được đánh giá ở runtime | `Reviews`, `Bookings`, `Host (Wolverine)` | `BookingCompletedHandler.cs:8-27`, `WolverineExtensions.cs:60-74` |
| `REV-02` | **P1** | `RatingSummary` tính cộng dồn từ `decimal(3,2)` làm tròn → `AverageRating` có thể vọt lên `5.01` | `Reviews`, `Search` | `RatingSummary.cs:25-50` |
| `REV-03` | **P2** | Thiếu validate độ dài tối đa (`Content` 2000, `ModerationReason` 500) gây HTTP `500` | `Reviews` | `Review.cs:60-61, 79-80` |
| `REV-04` | **P2** | Chưa bắt `DbUpdateConcurrencyException` & lỗi trùng `IX_reviews_booking_id` (HTTP `500`) | `Reviews` | `ReviewsApiService.cs:50-60, 121-125, 146-155` |
| `REV-05` | **P2** | Lỗi IDOR trả `401` thay vì `403`; header `Location` trỏ tới endpoint không tồn tại (`404`) | `Reviews` | `ReviewsErrors.cs:11`, `ReviewsEndpoints.cs:24-25` |
| `REV-06` | **P3** | Audit ghi `Status = "Visible"` thay vì `"Published"`; `PUT /hide` nhận `reason` qua query string | `Reviews`, `Audit` | `ReviewsEndpoints.cs:48-50, 85` |

---

## Chi tiết từng lỗi

### `REV-01`: `BookingCompletedHandler` là `internal` và không được đăng ký trong Wolverine
- **Mức độ ưu tiên:** `P0 — Khẩn cấp (Critical)`
- **Module:** `Reviews`
- **Module liên quan:** `Bookings` (phát `BookingCompleted`), `Host (Wolverine)`
- **Vị trí code:**
  - `be/src/Modules/Reviews/CarRental.Modules.Reviews/EventHandlers/BookingCompletedHandler.cs:8-27`
  - `be/src/Host/CarRental.Api/Extensions/WolverineExtensions.cs:60-74`
  - `be/tests/CarRental.IntegrationTests/Reviews/ReviewsIntegrationTests.cs:30-31`
- **Mô tả lỗi:** `BookingCompletedHandler` khai báo `internal sealed class`, không có `[WolverineHandler]` và không nằm trong danh sách `opts.Discovery.IncludeType<...>()`. Cơ chế `IncludeAssembly` của Wolverine chỉ quét các class `public`. Test tích hợp hiện tại (`ReviewsIntegrationTests.cs:30-31`) tự insert thẳng `ReviewableBooking` vào DB nên che khuất lỗi này.
- **Hậu quả nếu không sửa:**
  - **Tính năng đánh giá hỏng 100% trên production/staging:** mỗi khi đơn thuê hoàn tất và `Bookings` phát `BookingCompleted`, `reviews.reviewable_bookings` không bao giờ được ghi → mọi yêu cầu `POST /api/reviews/bookings/{bookingId}` của khách đều lỗi `400 review.invalid_booking`.
- **Kết quả mong đợi:**
  - Đổi `BookingCompletedHandler` thành `public sealed class` và gắn `[WolverineHandler]` (và/hoặc gọi `opts.Discovery.IncludeType<BookingCompletedHandler>()` trong `WolverineExtensions.cs`).
  - Viết integration test bắn sự kiện `BookingCompleted` thực tế qua `IMessageBus`.

---

### `REV-02`: `RatingSummary` bị sai số làm tròn cộng dồn, `AverageRating` có thể vượt `5.00` (`5.01`)
- **Mức độ ưu tiên:** `P1 — Cao (High)`
- **Module:** `Reviews`
- **Module liên quan:** `Search` (nhận `RatingSummaryUpdated`)
- **Vị trí code:**
  - `be/src/Modules/Reviews/CarRental.Modules.Reviews/Entities/RatingSummary.cs:25-50` (`AddRating`, `RemoveRating`)
- **Mô tả lỗi:** `RatingSummary` chỉ lưu `AverageRating` đã làm tròn (`decimal(3,2)`) và `TotalReviews`, rồi suy ngược tổng điểm bằng `AverageRating * TotalReviews`. Ví dụ: thêm `(5, 5, 4)` → `14/3 = 4.67`. Sau đó ẩn đánh giá 4 sao → `((4.67 * 3) - 4) / 2 = 10.01 / 2 = 5.005` → làm tròn `AwayFromZero` thành **`5.01`** (chỉ có `Math.Max(0m, ...)`, không chặn trần `5.00`).
- **Hậu quả nếu không sửa:**
  - Điểm đánh giá trung bình của xe bị sai lệch dần sau mỗi lần Admin ẩn/khôi phục đánh giá và có thể hiển thị vô lý **`5.01 / 5`** trên cả trang xe lẫn `Search`.
- **Kết quả mong đợi:** Lưu thêm cột số nguyên `RatingSum` trong `rating_summaries` (hoặc tính lại trực tiếp `SUM(rating)` / `COUNT(*)` từ các đánh giá `Published`), rồi tính `AverageRating = Math.Round((decimal)RatingSum / TotalReviews, 2, MidpointRounding.AwayFromZero)`.

---

### `REV-03`: Thiếu kiểm tra độ dài tối đa cho `Content` và `ModerationReason`
- **Mức độ ưu tiên:** `P2 — Trung bình (Medium)`
- **Module:** `Reviews`
- **Module liên quan:** Không
- **Vị trí code:**
  - `be/src/Modules/Reviews/CarRental.Modules.Reviews/Entities/Review.cs:60-61, 79-80`
  - `be/src/Modules/Reviews/CarRental.Modules.Reviews/Data/Configurations/ReviewConfiguration.cs:41-44, 56-58`
- **Mô tả lỗi:** DB giới hạn `content varchar(2000)` và `moderation_reason varchar(500)`, nhưng `Review.Create` / `Review.Hide` chỉ check `string.IsNullOrWhiteSpace`.
- **Hậu quả nếu không sửa:** Khách nhập bình luận >2000 ký tự hoặc Admin nhập lý do ẩn >500 ký tự sẽ làm nổ `DbUpdateException` (PostgreSQL `22001`) → trả HTTP `500` thay vì lỗi validation `400`.
- **Kết quả mong đợi:** Kiểm tra `content.Trim().Length <= 2000` và `reason.Trim().Length <= 500` trong domain (và validator), trả `Error.Validation` (`400`).

---

### `REV-04`: Chưa bắt `DbUpdateConcurrencyException` và lỗi trùng `IX_reviews_booking_id`
- **Mức độ ưu tiên:** `P2 — Trung bình (Medium)`
- **Module:** `Reviews`
- **Module liên quan:** Không
- **Vị trí code:**
  - `be/src/Modules/Reviews/CarRental.Modules.Reviews/Services/ReviewsApiService.cs:50-60, 121-125, 146-155`
- **Mô tả lỗi:** Các luồng tạo/ẩn/khôi phục đánh giá không bắt lỗi concurrent khi 2 request ghi trùng `IX_reviews_booking_id` hoặc cùng cập nhật `RatingSummary.Version` (`xmin`).
- **Hậu quả nếu không sửa:** Khách bấm đúp nút Gửi đánh giá hoặc 2 người cùng đánh giá 1 xe/2 Admin cùng kiểm duyệt sẽ nhận lỗi HTTP `500` thay vì `409 Conflict` hoặc được retry cập nhật lại `RatingSummary`.
- **Kết quả mong đợi:** Map lỗi unique `booking_id` sang `ReviewsErrors.AlreadyReviewed` (`409`) và bắt `DbUpdateConcurrencyException` (retry tính lại `RatingSummary` hoặc trả `409 Conflict`).

---

### `REV-05`: Lỗi IDOR trả `401` thay vì `403` & header `Location` trỏ sai (`404`)
- **Mức độ ưu tiên:** `P2 — Trung bình (Medium)`
- **Module:** `Reviews`
- **Module liên quan:** Không
- **Vị trí code:**
  - `be/src/Modules/Reviews/CarRental.Modules.Reviews/Errors/ReviewsErrors.cs:11`
  - `be/src/Modules/Reviews/CarRental.Modules.Reviews/Entities/Review.cs:51-52`
  - `be/src/Modules/Reviews/CarRental.Modules.Reviews/Endpoints/ReviewsEndpoints.cs:24-25`
- **Mô tả lỗi:**
  - Khi user đã đăng nhập cố đánh giá đơn của người khác (`customerId != booking.CustomerId`), `Review.Create` trả `Error.Unauthorized` (`401`) thay vì `Error.Forbidden` (`403`).
  - `POST /api/reviews/bookings/{bookingId}` trả header `Location: /api/reviews/{reviewId}` nhưng endpoint `GET /api/reviews/{reviewId}` chưa tồn tại.
- **Hậu quả nếu không sửa:**
  - Frontend interceptor bắt `401` sẽ tưởng token hết hạn, tự refresh token hoặc ép user đăng xuất oan thay vì hiện thông báo không có quyền.
  - Client gọi theo header `Location` nhận `404 Not Found`.
- **Kết quả mong đợi:** Đổi `ReviewsErrors.Unauthorized` sang `Error.Forbidden` (`403`); bổ sung `GET /api/reviews/{reviewId}` hoặc trỏ `Location` về URL hợp lệ.

---

### `REV-06`: Audit ghi sai tên trạng thái & `PUT /hide` bind `reason` qua query string
- **Mức độ ưu tiên:** `P3 — Thấp (Low)`
- **Module:** `Reviews`
- **Module liên quan:** `Audit`
- **Vị trí code:**
  - `be/src/Modules/Reviews/CarRental.Modules.Reviews/Endpoints/ReviewsEndpoints.cs:48-50, 85`
- **Mô tả lỗi:** Audit `afterState` của `Restore` ghi `Status = "Visible"` trong khi enum thực là `ReviewStatus.Published` (`"Published"`). Endpoint `PUT /{reviewId}/hide` bind `reason` từ query string thay vì JSON body (lệch chuẩn so với `Fleet`, `Support`, `Bookings`).
- **Hậu quả nếu không sửa:** Lọc/đối soát log audit theo trạng thái `"Published"` sẽ bỏ sót thao tác khôi phục; lý do kiểm duyệt có thể bị cắt hoặc dính trong access log URL.
- **Kết quả mong đợi:** Ghi `Status = ReviewStatus.Published.ToString()` và nhận JSON body `{ Reason }` cho `PUT /{reviewId}/hide` (lưu ý: check lại với FE nếu đổi contract).
