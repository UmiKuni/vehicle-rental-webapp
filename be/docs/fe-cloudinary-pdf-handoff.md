# Tài liệu Bàn giao cho Team Frontend: Cập nhật Cloudinary Storage & Hỗ trợ File PDF (KYC)

> **Nhánh Backend:** `fix/cloudinary-pdf-and-storage-quirks`  
> **Phạm vi ảnh hưởng tới FE:** `fe/` (KYC khách hàng và Handover), `admin-portal/` (trang Admin duyệt giấy tờ).

---

## 1. Tóm tắt các thay đổi phía Backend (`be/`)

Backend vừa khắc phục triệt để lỗi xử lý file PDF trên Cloudinary và chuẩn hóa toàn bộ cơ chế lưu trữ/bảo mật file cho `IImageStorage` ([CloudinaryImageStorage.cs](../src/Host/CarRental.Api/Infrastructure/Storage/CloudinaryImageStorage.cs) & [StorageValidation.cs](../src/Shared/CarRental.BuildingBlocks/Storage/StorageValidation.cs)):

1. **`storageKey` luôn kèm đuôi định dạng chuẩn (`.jpg`, `.png`, `.webp`, `.pdf`):**
   - Ví dụ mới: `identity/0193.../01936f00aabbccddeeff001122334455.pdf` hoặc `handover/0193.../01936f00aabbccddeeff001122334455.jpg`.
   - Các bản ghi cũ trong DB chưa có đuôi mở rộng vẫn được hỗ trợ tương thích ngược (backward-compatible).
   - **Lợi ích cho FE:** FE có thể kiểm tra trực tiếp `storageKey.toLowerCase().endsWith('.pdf')` để phân biệt tài liệu PDF với ảnh tĩnh mà không cần đoán từ URL.

2. **Sửa lỗi 404 & hỗ trợ xem trước (inline) cho PDF trên Cloudinary:**
   - Trước đây PDF được upload dưới dạng `raw` nhưng khi tạo link đọc (`GetUrl`) và xóa (`DeleteAsync`) lại gọi nhầm sang endpoint `image`, dẫn tới lỗi HTTP `404` và rò rỉ file.
   - Hiện tại PDF được định tuyến đúng sang `raw` kèm đuôi `.pdf` trong `public_id` và `attachment=false`, giúp trình duyệt mở xem trực tiếp (`Content-Type: application/pdf`) kể cả trên gói Cloudinary Free.

3. **URL riêng tư (`Private`) có thời hạn hết hạn thực sự trên Server Cloudinary:**
   - Thay vì gắn `?exp=...` giả lập vào link CDN tĩnh, Backend chuyển sang tạo link qua `DownloadPrivate` (`https://api.cloudinary.com/v1_1/<cloud>/<image|raw>/download?...&expires_at=<unix_timestamp>&signature=...`).
   - Thời hạn hiệu lực của từng loại URL riêng tư:
     - **Khách hàng tự xem trạng thái KYC** (`GET /api/users/me/verification-status`, `POST /api/users/me/documents/{type}`): **5 phút**.
     - **Ảnh biên bản giao/nhận xe** (`GET /api/handovers/{id}`, `POST /api/handovers/{id}/photos`): **10 phút**.
     - **Admin duyệt giấy tờ chờ xác minh** (`GET /api/users/verifications/pending`): **15 phút**.
   - Ảnh xe công khai của chủ xe (`Fleet` — `StorageVisibility.Public`) vẫn dùng link CDN công khai tốc độ cao (`https://res.cloudinary.com/.../image/upload/...`) và không hết hạn.

4. **Kiểm tra chữ ký byte thực tế của file (Magic Bytes Validation):**
   - Backend không còn chỉ tin vào `Content-Type` do trình duyệt gửi lên mà đọc trực tiếp header nhị phân của file (`%PDF-`, JPEG `FF D8 FF`, PNG `89 50 4E 47`, WebP `RIFF....WEBP`).
   - Nếu file bị đổi tên giả mạo (ví dụ ảnh `.heic` trên iPhone hoặc file `.png` bị đổi đuôi thành `.jpg`, hoặc file rỗng/hỏng), API sẽ trả về **HTTP `400 Bad Request`** (`application/problem+json`) với mã lỗi:
     - `errorCode: "storage.invalid_file_signature"` — nội dung nhị phân không khớp với `Content-Type` khai báo hoặc không phải định dạng hợp lệ.
     - Các mã lỗi cũ giữ nguyên: `"storage.unsupported_content_type"`, `"storage.file_too_large"` (tối đa **10 MB**), `"storage.empty_stream"`.

5. **Tự động dọn file cũ khi upload đè:**
   - Khi khách hàng upload lại giấy tờ cùng loại (`CCCD` / `GPLX`) hoặc chụp lại cùng một góc xe (`FrontLeft`, `FrontRight`, `RearLeft`, `RearRight`, `Dash`) khi biên bản ở trạng thái `Draft`, Backend tự động xóa file cũ trên Cloudinary sau khi lưu DB thành công. Link `accessUrl` / `viewUrl` cũ của mục đó sẽ lập tức hết hiệu lực.

---

## 2. Phân quyền định dạng file theo từng API

- **Cho phép cả Ảnh (`JPG`, `PNG`, `WEBP`) VÀ `PDF` (`application/pdf`, tối đa 10 MB):**
  - `POST /api/users/me/documents/{type}` (`type`: `CCCD` | `GPLX` | `Passport`).
- **CHỈ cho phép Ảnh (`JPG`, `PNG`, `WEBP`, tối đa 10 MB) — TỪ CHỐI `PDF`:**
  - `POST /api/fleet/vehicles/{id}/images` (ảnh đăng xe của Owner).
  - `POST /api/handovers/{id}/photos` (ảnh chụp 5 góc khi nhận/trả xe).

---

## 3. Trạng thái triển khai Frontend hiện tại

> Note: The Admin KYC review page is currently in `admin-portal/` at `../../admin-portal/src/features/admin/pages/IdentityVerificationsPage.tsx`; apply the guidance below there.

### 3.1. PDF trên trang Admin duyệt giấy tờ — đã triển khai

Trang [IdentityVerificationsPage.tsx](../../admin-portal/src/features/admin/pages/IdentityVerificationsPage.tsx) nhận diện `.pdf` từ `storageKey`, hiển thị PDF bằng `iframe` và có link mở tab mới; ảnh vẫn dùng preview ảnh. Danh sách pending được đọc theo `items` và phân trang hết các trang BE trả về.

### 3.2. Upload PDF KYC — đã triển khai

FE hiện cho phép một PDF gộp hai mặt hoặc hai ảnh riêng cho CCCD / GPLX. `ImageUploadZone` bỏ `capture="environment"` khi cho phép PDF và hiển thị tên file PDF thay vì dùng preview ảnh; chỉ ghép canvas khi cả hai đầu vào là ảnh.

### 3.3. Signed URL & lỗi upload — trạng thái hiện tại

- FE dùng signed URL do API trả về trực tiếp và không ghi `accessUrl` / `viewUrl` vào storage của trình duyệt.
- Admin Identity Review dùng `staleTime: 0` và có nút Refresh để lấy signed URL mới. KYC cá nhân dùng cache 2 phút; Handover tải lại chi tiết khi mở/focus và đồng bộ bản ghi đang mở mỗi 10 giây.
- `storage.invalid_file_signature` đã được ánh xạ thành hướng dẫn chọn JPG, PNG, WEBP hoặc PDF hợp lệ trong `getErrorMessage`.