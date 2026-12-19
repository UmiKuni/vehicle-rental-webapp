# Báo cáo lỗi — Module `Search`

- **Module chính:** `Search`
- **Các module / thành phần liên quan:** `Fleet`, `Pricing`, `Reviews`, `Availability`, `Host (Wolverine / Redis / Storage)`
- **Ngày kiểm tra:** `2026-12-19` (commit `6b0a935`)
- **Tổng số lỗi:** **5 lỗi** — `0 P0 (Khẩn cấp)` | `4 P1 (Cao)` | `1 P2 (Trung bình)` | `0 P3 (Thấp)`

---

## Bảng tóm tắt nhanh

| ID | Ưu tiên | Lỗi | Module liên quan | Vị trí chính |
|---|---|---|---|---|
| `SRC-01` | **P1** | Thiếu `PrimaryImageUrl` trong kết quả tìm kiếm & thiếu lọc xe trống theo khoảng ngày | `Search`, `Fleet`, `Availability`, `Host (Storage)` | `VehicleSearchRequest.cs`, `SearchApiService.cs:25-166` |
| `SRC-02` | **P1** | Luôn `ToListAsync()` toàn bộ bảng lên RAM, không dùng PostGIS, thiếu index & `.ValueGeneratedNever()` | `Search`, `BuildingBlocks` | `SearchApiService.cs:97-136`, `VehicleSearchDocumentConfiguration.cs:13-86` |
| `SRC-03` | **P1** | Lọc `Transmission` phân biệt hoa/thường & không validate; lệch key `SearchCacheKeys` | `Search`, `Fleet`, `Host (Redis)` | `SearchApiService.cs:88-89`, `SearchCacheKeys.cs:17` |
| `SRC-04` | **P1** | LWW dùng `<` thay vì `<=` (thrash cache), thiếu route queue `search-events`, `SemaphoreSlim` cục bộ | `Search`, `Host (Wolverine / Redis)` | `VehicleSearchDocument.cs:57-97`, `SearchEventHandlers.cs:16-127`, `WolverineExtensions.cs:75-77` |
| `SRC-05` | **P2** | `VisibleExpression` cho phép `Location == null` dù `ToDto` bắt non-null; dead DI & trùng `.csproj` | `Search` | `VehicleSearchDocument.cs:9-10`, `SearchModule.cs:28`, `CarRental.Modules.Search.csproj:5-11` |

---

## Chi tiết từng lỗi

### `SRC-01`: Thiếu `PrimaryImageUrl` trong kết quả tìm kiếm & thiếu lọc trống theo khoảng ngày
- **Mức độ ưu tiên:** `P1 — Cao (High)`
- **Module:** `Search`
- **Module liên quan:** `Fleet`, `Availability`, `Host (Storage / Cloudinary)`
- **Vị trí code:**
  - `be/src/Modules/Search/CarRental.Modules.Search.Contracts/Dtos/VehicleSearchRequest.cs:3-15`
  - `be/src/Modules/Search/CarRental.Modules.Search.Contracts/Dtos/VehicleSearchResultDto.cs:5-17`
  - `be/src/Modules/Search/CarRental.Modules.Search/Entities/VehicleSearchDocument.cs:15-29`
  - `be/src/Modules/Fleet/CarRental.Modules.Fleet.Contracts/Events/VehiclePublished.cs:6-44`
  - `be/src/Modules/Search/CarRental.Modules.Search/Services/SearchApiService.cs:25-166`
- **Mô tả lỗi:**
  - Kết quả tìm kiếm không có `PrimaryImageKey` hay `PrimaryImageUrl`.
  - `VehicleSearchRequest` không hỗ trợ tham số `StartTime`/`EndTime`, và `Search` không hề tích hợp với `Availability`.
- **Hậu quả nếu không sửa:**
  - Frontend buộc phải gọi thêm N request sang `GET /api/fleet/vehicles/{id}` cho mỗi trang tìm kiếm chỉ để lấy ảnh thumbnail (N+1 HTTP + DB), làm chậm trang chủ/tìm kiếm rõ rệt.
  - Khách thuê lọc theo ngày đi/ngày về vẫn thấy đầy xe đã bị đặt kín lịch → bấm vào đặt xe mới báo lỗi không còn trống, trải nghiệm người dùng rất tệ.
- **Kết quả mong đợi:**
  - Thêm `PrimaryImageKey` vào `VehiclePublished` và `VehicleSearchDocument`; resolve `PrimaryImageUrl` qua `IImageStorage` trong `SearchApiService.ToDto`.
  - Bổ sung `StartTime`/`EndTime` tùy chọn vào `VehicleSearchRequest` và hàm batch lấy danh sách xe bận từ `IAvailabilityApi` (chú ý tách hoặc bỏ qua cache phù hợp khi lọc theo ngày).

---

### `SRC-02`: Luôn `ToListAsync()` toàn bộ bảng lên RAM, không dùng PostGIS, thiếu DB index & `.ValueGeneratedNever()`
- **Mức độ ưu tiên:** `P1 — Cao (High)`
- **Module:** `Search`
- **Module liên quan:** `CarRental.BuildingBlocks` (`GeoPoint`)
- **Vị trí code:**
  - `be/src/Modules/Search/CarRental.Modules.Search/Services/SearchApiService.cs:97-136`
  - `be/src/Modules/Search/CarRental.Modules.Search/Data/Configurations/VehicleSearchDocumentConfiguration.cs:13-86`
  - `be/src/Modules/Search/CarRental.Modules.Search/SearchModule.cs:24`
  - `be/src/Shared/CarRental.BuildingBlocks/Domain/ValueObjects/GeoPoint.cs:75-89`
- **Mô tả lỗi:**
  - Dòng `109` luôn gọi `await query.OrderByDescending(...).ThenBy(...).ToListAsync(ct)` **kể cả khi không lọc theo tọa độ GPS**, kéo toàn bộ bảng `search.vehicle_search_documents` lên RAM rồi mới `.Skip().Take()`.
  - Dù đã cài `Npgsql.EntityFrameworkCore.PostgreSQL.NetTopologySuite` và bật extension `postgis` (`Initial_Search.cs:17-18`), tọa độ vẫn lưu dạng `double precision` (`location_lat`, `location_lon`) không có cột `geography` hay GiST index.
  - Ngoài `vehicle_id` (PK) và `vehicle_type`, không có bất kỳ index phụ nào; `Id` (`vehicle_id`) thiếu `.ValueGeneratedNever()`.
  - `GeoPoint.GetBoundingBox` chưa xử lý kinh tuyến ±180° và cực ±90°.
- **Hậu quả nếu không sửa:**
  - Hiệu năng sụp đổ tuyến tính theo tổng số xe: tốn băng thông DB, tăng RAM và độ trễ API vượt xa SLA khi dữ liệu tăng (đặc biệt khi cache miss hoặc bot scrape).
  - Mọi truy vấn lọc theo `is_published`, `price_from`, `seats`, `transmission`, `brand`/`model` đều full sequential scan.
- **Kết quả mong đợi:**
  - Thêm `.ValueGeneratedNever()` cho `Id`, dùng cột PostGIS `geography(Point, 4326)` + GiST index, lọc bằng `ST_DWithin` / sort bằng `ST_Distance` trong SQL.
  - Chạy `CountAsync()` + SQL `.Skip().Take()` thay vì load toàn bộ lên RAM; thêm partial composite index `(vehicle_type, transmission, seats, price_from, average_rating DESC) WHERE is_published = true AND price_from IS NOT NULL` và `pg_trgm` GIN index (`EF.Functions.ILike`) cho `brand`/`model`.

---

### `SRC-03`: Lọc `Transmission` phân biệt hoa/thường & không validate; lệch key `SearchCacheKeys`
- **Mức độ ưu tiên:** `P1 — Cao (High)`
- **Module:** `Search`
- **Module liên quan:** `Fleet` (`TransmissionType`), `Host (Redis / Cache)`
- **Vị trí code:**
  - `be/src/Modules/Search/CarRental.Modules.Search/Services/SearchApiService.cs:88-89`
  - `be/src/Modules/Search/CarRental.Modules.Search/Services/SearchCacheKeys.cs:17`
  - `be/src/Modules/Fleet/CarRental.Modules.Fleet.Contracts/Enums/TransmissionType.cs:3-7`
- **Mô tả lỗi:**
  - `d.Transmission == request.Transmission.Trim()` so khớp chính xác phân biệt hoa/thường với `"Auto"` / `"Manual"`. Truyền `auto`, `manual`, hoặc `Automatic` sẽ trả về rỗng. (Test hiện tại seed `"Automatic"` nên che mất bug này!)
  - `SearchCacheKeys.BuildQueryKey` không lowercase `Transmission` và không chuẩn hóa số thập phân (`100` vs `100.00` sinh 2 cache key khác nhau).
- **Hậu quả nếu không sửa:**
  - Người dùng/frontend lọc theo hộp số `"auto"` hoặc `"Automatic"` nhận **0 xe** dù hệ thống có đầy xe số tự động.
  - Phân mảnh cache Redis, giảm tỷ lệ cache hit.
- **Kết quả mong đợi:**
  - Parse và validate `Transmission` không phân biệt hoa/thường theo enum `TransmissionType` (giống cách xử lý `VehicleType` ở `lines 54-66`).
  - Chuẩn hóa lowercase cho `Transmission` và định dạng `decimal` (`G29`) trong `SearchCacheKeys.BuildQueryKey`. Sửa test seed đúng `"Auto"`/`"Manual"`.

---

### `SRC-04`: `SearchEventHandlers` dùng LWW `<` thay vì `<=`, thiếu route queue `search-events` và dùng `SemaphoreSlim` cục bộ
- **Mức độ ưu tiên:** `P1 — Cao (High)`
- **Module:** `Search`
- **Module liên quan:** `Fleet`, `Pricing`, `Reviews`, `Host (Wolverine / Redis)`
- **Vị trí code:**
  - `be/src/Modules/Search/CarRental.Modules.Search/Entities/VehicleSearchDocument.cs:57, 75, 86, 97`
  - `be/src/Modules/Search/CarRental.Modules.Search/EventHandlers/SearchEventHandlers.cs:16-127`
  - `be/src/Host/CarRental.Api/Extensions/WolverineExtensions.cs:75-77`
- **Mô tả lỗi:**
  - Điều kiện Last-Write-Wins (LWW) kiểm tra `<` thay vì `<=` nên message redelivery có cùng `OccurredAt` vẫn ghi lại DB và gọi `IncrementVersionAsync` xóa sạch cache tìm kiếm.
  - `WolverineExtensions.cs` chỉ route `VehiclePublished` và `PricingUpdated` vào queue `"search-events"`, bỏ quên `VehicleUnpublished` và `RatingSummaryUpdated` (chạy ở queue khác, mất thứ tự với `VehiclePublished`).
  - `static SemaphoreSlim` (`ProjectionLock`) chỉ khóa trong 1 process, vừa làm nghẽn toàn cục mọi xe trên 1 instance, vừa không chống được đụng độ insert PK khi scale nhiều replica.
- **Hậu quả nếu không sửa:**
  - Khi chạy đa replica trên Azure Container Apps, `VehiclePublished` và `VehicleUnpublished` chạy lệch queue có thể khiến xe **đã gỡ vẫn hiện trên Search** (khách vẫn thấy và đặt xe đã gỡ).
  - Concurrent event cho cùng 1 xe mới có thể nổ lỗi duplicate PK; message lặp lại làm tụt cache hit rate toàn hệ thống.
- **Kết quả mong đợi:**
  - Đổi LWW sang `occurredAt <= Last*EventAt.Value` (kèm kiểm tra `EventId` nếu cần giữ 2 event distinct cùng timestamp).
  - Route cả `VehicleUnpublished` và `RatingSummaryUpdated` vào `"search-events"`.
  - Thay `static SemaphoreSlim` bằng PostgreSQL upsert (`INSERT ... ON CONFLICT DO UPDATE`).

---

### `SRC-05`: `VisibleExpression` cho phép `Location == null`, đăng ký DI thừa và trùng `<ProjectReference>`
- **Mức độ ưu tiên:** `P2 — Trung bình (Medium)`
- **Module:** `Search`
- **Module liên quan:** Không
- **Vị trí code:**
  - `be/src/Modules/Search/CarRental.Modules.Search/Entities/VehicleSearchDocument.cs:9-10`
  - `be/src/Modules/Search/CarRental.Modules.Search/Services/SearchApiService.cs:151-166`
  - `be/src/Modules/Search/CarRental.Modules.Search/SearchModule.cs:28`
  - `be/src/Modules/Search/CarRental.Modules.Search/CarRental.Modules.Search.csproj:5-11`
- **Mô tả lỗi:**
  - Sau migration `20261110150856_MakeSearchLocationOptional.cs`, `Location` có thể `null`, nhưng `VisibleExpression` không lọc `document.Location != null`, còn `ToDto` dùng `document.Location!` (non-null assertion).
  - `SearchModule.cs:28` đăng ký thừa `AddScoped<SearchEventHandlers>()` (Wolverine tự khởi tạo handler).
  - `CarRental.Modules.Search.csproj` bị khai báo trùng `<ProjectReference>` cho `Fleet.Contracts`, `Pricing.Contracts`, và `Reviews.Contracts`.
- **Hậu quả nếu không sửa:**
  - Bất kỳ bản ghi nào có `Location == null` xuất hiện ở tìm kiếm không kèm GPS sẽ trả `null` cho field non-nullable `VehicleSearchResultDto.Location`, dễ gây crash trên frontend (ví dụ map component đọc `location.latitude`).
  - Mã nguồn và file `.csproj` thiếu gọn gàng, gây cảnh báo bảo trì.
- **Kết quả mong đợi:** Thêm `&& document.Location != null` vào `VisibleExpression`, bỏ đăng ký DI thừa và xóa các dòng `<ProjectReference>` trùng lặp.
