# Báo cáo lỗi — Module `Fleet`

- **Module chính:** `Fleet`
- **Các module / thành phần liên quan:** `Search`, `Bookings`, `Pricing`, `Availability`, `Reporting`, `Users`, `Audit`, `Host (Redis / Storage)`
- **Ngày kiểm tra:** `2026-12-19` (commit `6b0a935`)
- **Tổng số lỗi:** **7 lỗi** — `2 P0 (Khẩn cấp)` | `3 P1 (Cao)` | `2 P2 (Trung bình)` | `0 P3 (Thấp)`

---

## Bảng tóm tắt nhanh

| ID | Ưu tiên | Lỗi | Module liên quan | Vị trí chính |
|---|---|---|---|---|
| `FLT-01` | **P0** | Ngõ cụt state machine sau khi Admin `Unpublish` (`Hidden` + `HiddenByAdmin = true`) | `Fleet`, `Search`, `Audit` | `Vehicle.cs:188-257`, `FleetEndpoints.cs:240-252` |
| `FLT-02` | **P0** | Endpoint anonymous `GET /api/fleet/vehicles/{vehicleId}` làm lộ xe `Draft`, `PendingApproval`, `Hidden` | `Fleet`, `Bookings` | `FleetEndpoints.cs:153-156`, `FleetApiService.cs:48-70, 823-870` |
| `FLT-03` | **P1** | Tắt Optimistic Concurrency Control (`Vehicle.Version` / `xmin`) + migration rỗng | `Fleet` | `VehicleConfiguration.cs:85-89` |
| `FLT-04` | **P1** | Không chặn sửa thông số/ảnh khi `PendingApproval`/`Published`, thiếu sync ảnh chính sang `Search`, xóa DB trước xóa file | `Fleet`, `Search`, `Host (Storage)` | `Vehicle.cs:100-186`, `FleetApiService.cs:165-198, 288-395` |
| `FLT-05` | **P1** | `SubmitForApprovalAsync` không xóa cache `VehicleSummary` | `Fleet`, `Host (Redis)` | `FleetApiService.cs:200-201, 707-726` |
| `FLT-06` | **P2** | Thiếu endpoint danh sách xe chờ duyệt cho Admin và endpoint xóa xe `Draft` cho Owner | `Fleet` | `FleetEndpoints.cs:149-166`, `IFleetApi.cs` |
| `FLT-07` | **P2** | Thiếu `.ValueGeneratedNever()`, unique `(brand_id, name)`, FK nội bộ, N+1 sync Search, reason rỗng, `PlateNumber > 32` 500, thiếu audit Owner | `Fleet`, `Search`, `Audit` | `VehicleBrandConfiguration.cs`, `FleetApiService.cs:104-163, 440-632, 728-761` |

---

## Chi tiết từng lỗi

### `FLT-01`: Ngõ cụt state machine sau khi Admin `Unpublish`
- **Mức độ ưu tiên:** `P0 — Khẩn cấp (Critical)`
- **Module:** `Fleet`
- **Module liên quan:** `Search`, `Audit`
- **Vị trí code:**
  - `be/src/Modules/Fleet/CarRental.Modules.Fleet/Entities/Vehicle.cs:188-257` (`SubmitForApproval`, `Approve`, `Show`, `Unpublish`)
  - `be/src/Modules/Fleet/CarRental.Modules.Fleet/Errors/FleetErrors.cs:51`
  - `be/src/Modules/Fleet/CarRental.Modules.Fleet/Endpoints/FleetEndpoints.cs:240-252`
- **Mô tả lỗi:**
  - `Vehicle.Unpublish` chuyển trạng thái xe thành `Status = VehicleStatus.Hidden` và `HiddenByAdmin = true`.
  - Tuy nhiên: `Show()` chặn khi `HiddenByAdmin == true` (bắt gửi duyệt lại), `SubmitForApproval()` chỉ cho phép từ `Status == VehicleStatus.Draft`, và `Approve()` chỉ cho phép từ `Status == VehicleStatus.PendingApproval`.
  - Đồng thời audit log tại `FleetEndpoints.cs:249` ghi sai `Status = "Draft"` dù trạng thái thực trong DB là `"Hidden"`.
- **Hậu quả nếu không sửa:**
  - Bất kỳ xe nào từng bị Admin gỡ (`Unpublish`) sẽ **bị khóa vĩnh viễn** — chủ xe không thể sửa rồi gửi duyệt lại, Admin cũng không thể duyệt lại được, chỉ còn cách sửa tay trong PostgreSQL.
  - Dữ liệu audit không khớp thực tế DB, gây nhầm lẫn khi đối soát.
- **Kết quả mong đợi:**
  - Hoặc `Unpublish` chuyển về `VehicleStatus.Draft` (giữ `HiddenByAdmin = true` và xóa cờ khi `Approve`), hoặc cho phép `SubmitForApproval()` khi `Status == Hidden && HiddenByAdmin == true`.
  - Sửa audit log ghi đúng `Status` thực tế của xe sau khi unpublish.

---

### `FLT-02`: Endpoint anonymous `GET /api/fleet/vehicles/{vehicleId}` làm lộ xe chưa xuất bản
- **Mức độ ưu tiên:** `P0 — Khẩn cấp (Critical)`
- **Module:** `Fleet`
- **Module liên quan:** `Bookings` (dùng chung `IFleetApi.GetVehicleSummaryAsync`)
- **Vị trí code:**
  - `be/src/Modules/Fleet/CarRental.Modules.Fleet/Endpoints/FleetEndpoints.cs:153-156`
  - `be/src/Modules/Fleet/CarRental.Modules.Fleet/Services/FleetApiService.cs:48-70, 823-870` (`GetVehicleSummaryAsync`, `ToSummary`)
- **Mô tả lỗi:** Endpoint public không yêu cầu đăng nhập gọi thẳng `IFleetApi.GetVehicleSummaryAsync(vehicleId)` mà không lọc trạng thái. `ToSummary` (`line 835`) chỉ ẩn danh sách `ImageUrls`, nhưng vẫn trả về `OwnerId`, `PlateNumber`, tọa độ GPS `Location`, `Address`, `PrimaryImageKey` và `PrimaryImageUrl` cho cả xe `Draft`, `PendingApproval`, `Hidden` / `HiddenByAdmin`.
- **Hậu quả nếu không sửa:**
  - **Rò rỉ thông tin riêng tư và xe nội bộ:** bất kỳ ai (không cần đăng nhập) có `vehicleId` đều xem được biển số xe, vị trí GPS chính xác, địa chỉ và `OwnerId` của những xe chủ xe chưa công khai hoặc Admin đã gỡ do vi phạm.
- **Kết quả mong đợi:**
  - Với HTTP endpoint công khai, chỉ trả về xe có `Status == Published && !HiddenByAdmin`, trừ khi người gọi đã đăng nhập đúng là `Owner` của xe hoặc `Admin` (ngược lại trả `404 Not Found`).
  - Giữ nguyên `IFleetApi.GetVehicleSummaryAsync` cho các module nội bộ gọi in-process.

---

### `FLT-03`: Tắt Optimistic Concurrency Control (`Vehicle.Version` / `xmin`) + migration rỗng
- **Mức độ ưu tiên:** `P1 — Cao (High)`
- **Module:** `Fleet`
- **Module liên quan:** `Search` (có thể nhận sự kiện lệch thứ tự/trạng thái)
- **Vị trí code:**
  - `be/src/Modules/Fleet/CarRental.Modules.Fleet/Data/Configurations/VehicleConfiguration.cs:85-89`
  - `be/src/Modules/Fleet/CarRental.Modules.Fleet/Data/Migrations/20261110152034_TestFleetVersionMapping.cs`
- **Mô tả lỗi:** `VehicleConfiguration` đặt `.IsConcurrencyToken(false)` cho `v.Version` (`xmin`). Ngoài ra còn sót migration thử nghiệm rỗng `20261110152034_TestFleetVersionMapping.cs`.
- **Hậu quả nếu không sửa:**
  - Khi xảy ra thao tác đồng thời (ví dụ chủ xe `UpdateDetails`/`Hide` cùng lúc với Admin `Approve`/`Unpublish`), request sau ghi đè âm thầm kết quả của request trước (lost update), có thể đưa xe bị từ chối/gỡ về lại trạng thái sai hoặc làm lệch trạng thái với `Search`.
- **Kết quả mong đợi:**
  - Bật lại `.IsRowVersion()` (concurrency token) cho `Vehicle.Version` và bắt `DbUpdateConcurrencyException` trả `409 Conflict`.
  - Dọn dẹp hoặc ghi chú rõ migration thử nghiệm rỗng ở đợt chuẩn hóa migration.

---

### `FLT-04`: Không chặn sửa thông số/ảnh khi `PendingApproval`/`Published`, thiếu sync ảnh chính sang `Search`, và xóa DB trước khi xóa file
- **Mức độ ưu tiên:** `P1 — Cao (High)`
- **Module:** `Fleet`
- **Module liên quan:** `Search`, `Host (Storage / Cloudinary)`
- **Vị trí code:**
  - `be/src/Modules/Fleet/CarRental.Modules.Fleet/Entities/Vehicle.cs:100-186`
  - `be/src/Modules/Fleet/CarRental.Modules.Fleet/Services/FleetApiService.cs:165-198, 288-395` (`UpdateVehicleAsync`, `AddImageAsync`, `RemoveImageAsync`, `SetPrimaryImageAsync`)
- **Mô tả lỗi:**
  - `Vehicle.UpdateDetails` không kiểm tra `Status`, cho phép chủ xe thay đổi hãng, mẫu xe, loại xe (`Car`/`Motorbike`), số ghế, hộp số, địa chỉ, tọa độ GPS khi xe đang chờ duyệt (`PendingApproval`) hoặc đã duyệt (`Published`).
  - `AddImage`/`RemoveImage`/`SetPrimaryImage` cũng không kiểm tra `Status`, và không phát sự kiện cập nhật `Search` khi ảnh chính thay đổi.
  - `RemoveImageAsync` (`lines 351-353`) commit xóa row khỏi DB **trước** rồi mới gọi `_imageStorage.DeleteAsync`.
- **Hậu quả nếu không sửa:**
  - **Gian lận/bait-and-switch:** Chủ xe gửi duyệt một xe hợp lệ, sau khi được duyệt lại đổi sang xe khác/số ghế khác/ảnh khác mà không qua kiểm duyệt Admin; ảnh trên `Search` không đồng bộ với ảnh mới.
  - Nếu xóa file trên Cloudinary lỗi (timeout/mạng), API báo lỗi cho người dùng nhưng row ảnh trong DB đã mất vĩnh viễn và file trên Cloudinary trở thành file mồ côi.
- **Kết quả mong đợi:**
  - Chỉ cho phép sửa thông số & ảnh khi ở trạng thái `Draft`/`Hidden` (hoặc yêu cầu đưa về duyệt lại nếu đổi thông số quan trọng).
  - Bổ sung `PrimaryImageKey` vào `VehiclePublished` và phát cập nhật sang `Search` khi đổi ảnh chính của xe `Published`.
  - Bắt lỗi và ghi log/retry nền khi xóa file trên storage thay vì fail response sau khi DB đã commit.

---

### `FLT-05`: `SubmitForApprovalAsync` không xóa cache `VehicleSummary`
- **Mức độ ưu tiên:** `P1 — Cao (High)`
- **Module:** `Fleet`
- **Module liên quan:** `Host (Redis / Cache)`
- **Vị trí code:**
  - `be/src/Modules/Fleet/CarRental.Modules.Fleet/Services/FleetApiService.cs:200-201, 707-726` (`SubmitForApprovalAsync`, `ExecuteOwnerVehicleActionAsync`)
- **Mô tả lỗi:** `ExecuteOwnerVehicleActionAsync` không gọi `InvalidateVehicleSummaryAsync(vehicleId, ct)` (khác với `ExecuteVehicleActionAsync:653`).
- **Hậu quả nếu không sửa:** Ngay sau khi chủ xe gửi duyệt, `GetVehicleSummaryAsync` vẫn trả `Status = "Draft"` cũ trong tối đa 5 phút (`VehicleSummaryCacheTtl`), khiến UI/caller hiểu nhầm xe chưa được gửi duyệt.
- **Kết quả mong đợi:** Gọi `await InvalidateVehicleSummaryAsync(vehicleId, ct);` bên trong `ExecuteOwnerVehicleActionAsync`.

---

### `FLT-06`: Thiếu endpoint hàng đợi xe chờ duyệt cho Admin và endpoint xóa xe `Draft` cho Owner
- **Mức độ ưu tiên:** `P2 — Trung bình (Medium)`
- **Module:** `Fleet`
- **Module liên quan:** Không
- **Vị trí code:**
  - `be/src/Modules/Fleet/CarRental.Modules.Fleet/Endpoints/FleetEndpoints.cs:149-166`
  - `be/src/Modules/Fleet/CarRental.Modules.Fleet.Contracts/IFleetApi.cs`
- **Mô tả lỗi:** `GET /api/fleet/vehicles` chỉ trả xe `Published && !HiddenByAdmin`. Không có endpoint nào để Admin lấy danh sách xe `PendingApproval` cần duyệt, và không có `DELETE /api/fleet/vehicles/{id}` để chủ xe xóa xe nháp.
- **Hậu quả nếu không sửa:** Admin không có cách nào tìm thấy xe đang chờ duyệt qua API (phải biết trước ID), và chủ xe tạo nhầm xe nháp không thể dọn bỏ khỏi danh sách cá nhân.
- **Kết quả mong đợi:** Thêm endpoint `GET /api/fleet/vehicles/pending` (hoặc filter `status` cho `AdminOnly`) và `DELETE /api/fleet/vehicles/{id}` (chỉ cho xe `Draft` chưa có booking).

---

### `FLT-07`: Thiếu ràng buộc DB, lỗi xử lý Catalog CRUD, N+1 sync Search và thiếu audit thao tác Owner
- **Mức độ ưu tiên:** `P2 — Trung bình (Medium)`
- **Module:** `Fleet`
- **Module liên quan:** `Search`, `Audit`
- **Vị trí code:**
  - `be/src/Modules/Fleet/CarRental.Modules.Fleet/Data/Configurations/VehicleBrandConfiguration.cs:13-16`
  - `be/src/Modules/Fleet/CarRental.Modules.Fleet/Data/Configurations/VehicleModelConfiguration.cs:14-36`
  - `be/src/Modules/Fleet/CarRental.Modules.Fleet/Data/Configurations/VehicleConfiguration.cs:33-39`
  - `be/src/Modules/Fleet/CarRental.Modules.Fleet/Services/FleetApiService.cs:104-163, 440-632, 728-761, 890`
  - `be/src/Modules/Fleet/CarRental.Modules.Fleet/Entities/Vehicle.cs:215-236`
  - `be/src/Modules/Fleet/CarRental.Modules.Fleet/Endpoints/FleetEndpoints.cs:168-183, 226-235, 295`
- **Mô tả lỗi:**
  - `VehicleBrand` và `VehicleModel` dùng `Guid.CreateVersion7()` nhưng thiếu `.ValueGeneratedNever()`.
  - `vehicle_models` thiếu unique index `(brand_id, name)` và FK tới `vehicle_brands(id)`; `vehicles` thiếu FK nội bộ schema tới brand/model.
  - Kiểm tra trùng tên brand/model (`item.Name == name`) phân biệt hoa/thường (`"Toyota"` và `"toyota"` đều tạo được), và CRUD brand/model không bắt `DbUpdateException` dù đã định nghĩa `TryGetUniqueConstraintError`.
  - `RefreshVehicleSearchDocumentsAsync` (`lines 751-761`) chạy 2 query cho từng xe (N+1) và publish ngoài transaction DB.
  - `Vehicle.Reject` và `Vehicle.Unpublish` chấp nhận `reason` rỗng; `Vehicle.Create` không chặn `PlateNumber.Length > 32` hay `BrandId`/`ModelId` rỗng; `CreateVehicleAsync:106` chỉ gọi `GetProfileAsync` mà không kiểm tra role/status của owner; `UpdateModelAsync:591` trả nhầm lỗi `FleetErrors.ModelInUse` (thông báo "cannot be deleted").
  - Các endpoint thao tác xe của Owner (create/update/submit/hide/show/xóa ảnh) chưa ghi audit log.
- **Hậu quả nếu không sửa:**
  - Dữ liệu danh mục bị trùng/mồ côi, concurrent CRUD gây HTTP `500`, nhập biển số >32 ký tự gây HTTP `500`, đổi tên hãng nhiều xe làm nghẽn DB và dễ lệch dữ liệu với `Search` nếu lỗi giữa chừng.
  - Admin có thể từ chối/gỡ xe mà không ghi lý do; thiếu audit khi tranh chấp về thông số/trạng thái xe.
- **Kết quả mong đợi:**
  - Thêm `.ValueGeneratedNever()`, unique index không phân biệt hoa/thường (`lower(name)`), FK nội bộ schema, bắt `DbUpdateException` trả `409`.
  - Batch load brand/model trong `RefreshVehicleSearchDocumentsAsync`, validate `reason` bắt buộc khi `Reject`/`Unpublish`, validate độ dài `PlateNumber <= 32`, sửa error code `UpdateModelAsync`, và gắn `IAuditRecorder` cho các thao tác Owner.
