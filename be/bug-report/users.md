# Báo cáo lỗi — Module `Users`

- **Module chính:** `Users`
- **Các module / thành phần liên quan:** `Host (CarRental.Api / Auth / Redis / Storage)`, `Bookings`, `Fleet`, `Notifications`, `Audit`
- **Ngày kiểm tra:** `2026-12-19` (commit `6b0a935`)
- **Tổng số lỗi:** **10 lỗi** — `1 P0 (Khẩn cấp)` | `5 P1 (Cao)` | `4 P2 (Trung bình)` | `0 P3 (Thấp)`

---

## Bảng tóm tắt nhanh

| ID | Ưu tiên | Lỗi | Module liên quan | Vị trí chính |
|---|---|---|---|---|
| `USR-01` | **P0** | IDOR chèn `StorageKey` tùy ý khi nộp KYC & lỗi nộp lại hồ sơ `Rejected` | `Users`, `Host (Storage)`, `Handover` | `UsersApiService.cs:413, 443, 569-584` |
| `USR-02` | **P1** | Thiếu validate email, chuẩn hóa SĐT và độ mạnh mật khẩu | `Users`, `BuildingBlocks` | `User.cs:66-75`, `UsersApiService.cs:126-144` |
| `USR-03` | **P1** | `BanAsync` không thu hồi refresh token DB, thiếu chặn tự ban/ban Admin, lệch độ chính xác `tokens_valid_after` | `Users`, `Host (Redis / Auth)` | `UsersApiService.cs:304-346, 744-750` |
| `USR-04` | **P1** | Thiếu refresh-token reuse detection, lệch HTTP `400` vs `401`, `LogoutAsync` không check chủ sở hữu | `Users` | `UsersApiService.cs:200-254`, `UsersEndpoints.cs:43-63` |
| `USR-05` | **P1** | Lỗ hổng OAuth: Account Pre-Hijacking, thiếu check `iss`, `AllowedRedirectUris` rỗng fail-open | `Users`, `Host (Auth)` | `OAuthTokenValidator.cs:55-90`, `UsersApiService.cs:781-849` |
| `USR-06` | **P1** | `DocumentNumber` và `LicenseNumber` chỉ validate rồi bỏ, không lưu DB | `Users` | `UsersApiService.cs:409-446`, `IdentityDocument.cs:9-34` |
| `USR-07` | **P2** | `OnTokenValidated` projection kéo 4 `AutoInclude` joins; `OnForbidden` gán nhầm lỗi & sai `Content-Type` | `Users`, `Host (Auth)` | `UsersModule.cs:143-152, 181-197` |
| `USR-08` | **P2** | `GetAllUsersAsync` load toàn bộ bảng `users` lên RAM; `GetPendingVerificationsAsync` không phân trang | `Users`, `Host (Storage)` | `UsersApiService.cs:348-390, 479-507` |
| `USR-09` | **P2** | `BannedUserCleanupService` là dead code chưa đăng ký & thiếu `BannedAt` | `Users` | `BannedUserCleanupService.cs:11-62` |
| `USR-10` | **P2** | Thiếu `.ValueGeneratedNever()`, thiếu FK/index, register concurrent 500, `GET /{userId}/profile` chặn Admin, thiếu Owner Onboarding & audit | `Users`, `Audit`, `Fleet`, `Bookings` | `ExternalLoginConfiguration.cs`, `UsersEndpoints.cs:54,95,134,151,397` |

---

## Chi tiết từng lỗi

### `USR-01`: IDOR chèn `StorageKey` tùy ý trong `VerifyIdAsync` & `VerifyDriverLicenseAsync`
- **Mức độ ưu tiên:** `P0 — Khẩn cấp (Critical)`
- **Module:** `Users`
- **Module liên quan:** `Host (Storage / Cloudinary)`, `Handover` (cùng dùng chung private bucket/storage)
- **Vị trí code:**
  - `be/src/Modules/Users/CarRental.Modules.Users/Services/UsersApiService.cs:413, 443, 569-584` (`VerifyIdAsync`, `VerifyDriverLicenseAsync`, `MapToDocumentDto`)
  - `be/src/Modules/Users/CarRental.Modules.Users/Entities/User.cs:231-265, 283` (`SubmitIdentityDocument`)
  - `be/src/Modules/Users/CarRental.Modules.Users.Contracts/Dtos/UserVerificationDtos.cs:8-18` (`VerifyIdDocumentDto`, `VerifyDriverLicenseDto`)
- **Mô tả lỗi:**
  - `VerifyIdDocumentDto.StorageKey` và `VerifyDriverLicenseDto.StorageKey` nhận trực tiếp giá trị từ client và ghi vào `IdentityDocument.StorageKey` mà không kiểm tra prefix `identity/{userId:N}/` hay file có tồn tại thuộc sở hữu của user đó không.
  - Khi gọi `GET /api/users/me/verification-status`, server gọi `_imageStorage.GetUrl(doc.StorageKey, StorageVisibility.Private, ...)` (`UsersApiService.cs:571`) và cấp signed URL tải xuống trực tiếp.
  - Ngoài ra, thay thế `StorageKey` qua 2 API này không xóa file cũ trên storage, và nếu nộp lại một giấy tờ đang `Rejected` mà không truyền `StorageKey` (`User.cs:283`), method âm thầm trả `Success` nhưng trạng thái vẫn kẹt ở `Rejected`.
- **Hậu quả nếu không sửa:**
  - **Rò rỉ nghiêm trọng dữ liệu định danh (CCCD/GPLX) và ảnh riêng tư chéo người dùng:** bất kỳ user nào đã đăng nhập cũng có thể đoán/truyền `StorageKey` private của người khác (hoặc ảnh bàn giao xe của `Handover`) để lấy signed URL hợp lệ và tải về.
  - Rác file riêng tư tích tụ trên Cloudinary do file cũ không được dọn khi thay thế.
  - Người dùng nộp lại hồ sơ bị từ chối tưởng đã thành công (API trả 200) nhưng trạng thái vẫn bị kẹt `Rejected`, không bao giờ được duyệt lại.
- **Kết quả mong đợi:**
  - Bỏ `StorageKey` khỏi `VerifyIdDocumentDto` / `VerifyDriverLicenseDto` (chỉ nhận file qua endpoint upload server-side) hoặc bắt buộc validate chặt prefix `identity/{userId:N}/` và kiểm tra file tồn tại trên storage.
  - Xóa file cũ sau khi `SaveChangesAsync` thành công nếu bị thay thế.
  - Từ chối rõ ràng (`400 Bad Request`) khi người dùng nộp lại giấy tờ đang `Rejected` mà không kèm upload file mới.

---

### `USR-02`: Thiếu validate định dạng email, chuẩn hóa SĐT và độ mạnh mật khẩu
- **Mức độ ưu tiên:** `P1 — Cao (High)`
- **Module:** `Users`
- **Module liên quan:** `CarRental.BuildingBlocks` (`PhoneNumber` VO), `Notifications` (gửi email/SMS)
- **Vị trí code:**
  - `be/src/Modules/Users/CarRental.Modules.Users/Entities/User.cs:66-75` (`ValidateRegistrationContact`)
  - `be/src/Modules/Users/CarRental.Modules.Users/Services/UsersApiService.cs:126-144, 706-728` (`RegisterAsync`, `ResetPasswordAsync`)
- **Mô tả lỗi:**
  - Đăng ký và đặt lại mật khẩu chỉ kiểm tra `string.IsNullOrWhiteSpace` trên `Email`, `Phone`, và `Password`. Value Object `PhoneNumber` có sẵn trong `CarRental.BuildingBlocks` không được dùng.
  - SĐT không được chuẩn hóa trước khi kiểm tra trùng và khi đăng nhập (`+84901234567` vs `0901234567` được coi là hai giá trị khác nhau).
- **Hậu quả nếu không sửa:**
  - Người dùng/bot có thể tạo tài khoản với email rác (`"foo"`), SĐT không hợp lệ (`"abc"`), hoặc mật khẩu 1 ký tự — dễ bị brute-force chiếm tài khoản và làm hỏng luồng gửi email xác thực/đặt lại mật khẩu cũng như SMS.
  - Cùng một số điện thoại thật có thể đăng ký 2 tài khoản khác nhau (`090...` và `+8490...`), đồng thời người dùng đăng nhập bằng format khác lúc đăng ký sẽ bị báo sai thông tin.
- **Kết quả mong đợi:**
  - Validate định dạng email hợp lệ, chuẩn hóa và kiểm tra SĐT qua `PhoneNumber` VO ở cả `RegisterAsync` lẫn `LoginAsync`.
  - Áp dụng chung chính sách độ mạnh mật khẩu (tối thiểu độ dài, độ phức tạp) cho cả `RegisterAsync` và `ResetPasswordAsync`.

---

### `USR-03`: `BanAsync` không thu hồi refresh token DB, thiếu chặn tự ban/ban Admin và lệch độ chính xác `tokens_valid_after`
- **Mức độ ưu tiên:** `P1 — Cao (High)`
- **Module:** `Users`
- **Module liên quan:** `Host (Redis / Auth)`
- **Vị trí code:**
  - `be/src/Modules/Users/CarRental.Modules.Users/Services/UsersApiService.cs:304-346, 744-750` (`BanAsync`, `UnbanAsync`, `ResetPasswordAsync`)
  - `be/src/Modules/Users/CarRental.Modules.Users/Entities/User.cs:391-401` (`Ban`)
  - `be/src/Modules/Users/CarRental.Modules.Users/UsersModule.cs:123-133` (`OnTokenValidated`)
  - `be/src/Host/CarRental.Api/Infrastructure/Redis/RedisTokenRevocationStore.cs:65`
  - `be/src/Shared/CarRental.BuildingBlocks/Auth/InMemoryTokenRevocationStore.cs:64`
- **Mô tả lỗi:**
  - `BanAsync` không thu hồi các `refresh_tokens` đang hoạt động trong DB.
  - `BanAsync` và `User.Ban` không chặn admin tự khóa chính mình (`userId == adminId`) hoặc khóa một `Admin` khác; tham số `adminId` và `reason` bị bỏ qua ở domain.
  - `RedisTokenRevocationStore` cắt `validAfter` xuống giây nguyên (`ToUnixTimeSeconds()`), còn `InMemoryTokenRevocationStore` giữ mili-giây/tick. `UsersModule.cs:128` lại so sánh `<` nghiêm ngặt với `FromUnixTimeSeconds(iat)`.
- **Hậu quả nếu không sửa:**
  - Khi một user bị ban rồi unban, các refresh token cũ từ thiết bị bị lộ trước lúc ban vẫn sống tới 30 ngày và lấy được access token mới.
  - Admin có thể vô tình tự khóa mình hoặc khóa chéo Admin khác gây mất quyền quản trị hệ thống, lại không có lịch sử ai ban và vì lý do gì.
  - Khi dùng Redis: token cấp trước lúc `ResetPasswordAsync`/`BanAsync` trong **cùng 1 giây** có `iat == validAfter`, nên vẫn hợp lệ thay vì bị thu hồi. Ngược lại khi dùng InMemory (dev/test): token **mới** cấp sau khi reset/unban trong cùng 1 giây bị từ chối oan do `iat.000 < validAfter.xxx`.
- **Kết quả mong đợi:**
  - Thu hồi toàn bộ `RefreshTokens` đang active khi `BanAsync`.
  - Chặn tự ban và cấm ban tài khoản `UserRole.Admin` (trừ quy trình đặc biệt).
  - Thống nhất độ chính xác Unix milliseconds (hoặc quy tắc so sánh `<=` + làm tròn nhất quán) giữa `RedisTokenRevocationStore`, `InMemoryTokenRevocationStore` và `UsersModule`.

---

### `USR-04`: Thiếu Refresh-Token Reuse Detection, lệch mã HTTP `400` vs `401` và `LogoutAsync` thiếu kiểm tra chủ sở hữu
- **Mức độ ưu tiên:** `P1 — Cao (High)`
- **Module:** `Users`
- **Module liên quan:** `Host (Auth)`
- **Vị trí code:**
  - `be/src/Modules/Users/CarRental.Modules.Users/Services/UsersApiService.cs:200-254` (`RefreshAsync`, `LogoutAsync`)
  - `be/src/Modules/Users/CarRental.Modules.Users/Endpoints/UsersEndpoints.cs:43-63`
- **Mô tả lỗi:**
  - Khi một refresh token đã bị rotate (`RevokedAt != null`) được gửi lại ở `RefreshAsync`, hệ thống chỉ trả `UsersErrors.RefreshTokenExpired` (`400` `Error.Validation`, trái với khai báo `.ProducesProblem(401)`) mà không thu hồi chuỗi token của user.
  - `LogoutAsync` không kiểm tra `existing.UserId == currentUserId`; endpoint `UsersEndpoints.cs:57` bỏ qua `Result` trả về từ `LogoutAsync`.
- **Hậu quả nếu không sửa:**
  - Nếu refresh token bị đánh cắp và sử dụng song song với chủ tài khoản, hệ thống không phát hiện được hành vi replay để ép đăng xuất tất cả phiên — kẻ tấn công tiếp tục giữ phiên hợp lệ.
  - Bất kỳ user nào đăng nhập cũng có thể thu hồi refresh token của người khác nếu biết giá trị token; client FE dựa vào HTTP `401` để ép redirect về trang login sẽ xử lý sai vì API trả `400`.
- **Kết quả mong đợi:**
  - Trả `401 Unauthorized` (`Error.Unauthorized`) khi refresh token không hợp lệ/hết hạn.
  - Nếu phát hiện token đã `RevokedAt != null` bị dùng lại, thu hồi toàn bộ active refresh token của `existing.UserId`.
  - Truyền `GetUserId(principal)` vào `LogoutAsync`, kiểm tra `existing.UserId == userId`, và trả kết quả `Result` đúng ở endpoint.

---

### `USR-05`: Lỗ hổng OAuth (Account Pre-Hijacking, thiếu check `iss`, `AllowedRedirectUris` fail-open)
- **Mức độ ưu tiên:** `P1 — Cao (High)`
- **Module:** `Users`
- **Module liên quan:** `Host (Auth / Configuration)`
- **Vị trí code:**
  - `be/src/Modules/Users/CarRental.Modules.Users/Services/OAuthTokenValidator.cs:55-90` (`GoogleOAuthTokenValidator`, `ExchangeCodeForIdTokenAsync`)
  - `be/src/Modules/Users/CarRental.Modules.Users/Services/UsersApiService.cs:781-849` (`LoginWithOAuthAsync`, `LinkOAuthProviderAsync`)
- **Mô tả lỗi:**
  - `LoginWithOAuthAsync` (`lines 781-796`) tự động liên kết Google vào tài khoản có sẵn trùng `identity.Email` và đánh dấu `MarkEmailVerified` (bỏ qua `Result` trả về), kể cả khi tài khoản cũ do kẻ tấn công tạo trước bằng mật khẩu nhưng **chưa xác thực email**.
  - `GoogleOAuthTokenValidator` gửi raw `id_token` qua query string đến endpoint `tokeninfo` của Google (dễ bị ghi vào HTTP log) và không kiểm tra claim `iss`.
  - Khi `AllowedRedirectUris` để rỗng (mặc định `[]`), `ExchangeCodeForIdTokenAsync` (`lines 87-89`) chấp nhận **mọi** `RedirectUri`.
  - `LinkOAuthProviderAsync` không kiểm tra `identity.EmailVerified` và `user.EnsureCanAuthenticate()`.
- **Hậu quả nếu không sửa:**
  - **Chiếm tài khoản (Account Pre-Hijacking):** Kẻ tấn công đăng ký trước email của nạn nhân bằng mật khẩu biết sẵn (không cần xác thực email). Sau đó nạn nhân đăng nhập bằng Google → hệ thống tự gắn Google vào tài khoản đó và đánh dấu email đã xác thực. Kẻ tấn công vẫn đăng nhập được vào tài khoản thật của nạn nhân bằng mật khẩu cũ.
  - Cấu hình `AllowedRedirectUris` bị quên ở production sẽ cho phép redirect URI tùy ý (rủi ro rò rỉ auth code / open redirect).
  - Raw Google `id_token` có thể lộ trong log hạ tầng; user bị khóa hoặc email Google chưa verify vẫn có thể liên kết OAuth.
- **Kết quả mong đợi:**
  - Xác thực Google `id_token` cục bộ bằng JWKS + `JwtSecurityTokenHandler` (kiểm tra đủ chữ ký, `iss`, `aud`, `exp`).
  - Fail closed (từ chối) khi `AllowedRedirectUris` rỗng.
  - Không tự động link Google vào tài khoản mật khẩu chưa verify email (hoặc phải xóa/vô hiệu mật khẩu cũ + thu hồi mọi phiên trước đó). Kiểm tra `EmailVerified` và `EnsureCanAuthenticate()` ở `LinkOAuthProviderAsync`.

---

### `USR-06`: `DocumentNumber` và `LicenseNumber` được validate nhưng không lưu DB
- **Mức độ ưu tiên:** `P1 — Cao (High)`
- **Module:** `Users`
- **Module liên quan:** Không (ảnh hưởng luồng xét duyệt KYC của Admin)
- **Vị trí code:**
  - `be/src/Modules/Users/CarRental.Modules.Users/Services/UsersApiService.cs:409-446` (`VerifyIdAsync`, `VerifyDriverLicenseAsync`)
  - `be/src/Modules/Users/CarRental.Modules.Users/Entities/IdentityDocument.cs:9-34`
- **Mô tả lỗi:** `VerifyIdAsync` và `VerifyDriverLicenseAsync` gọi `IdentityDocument.ValidateNumber(...)` để kiểm tra định dạng số CCCD/GPLX nhưng không có cột lưu giá trị này trong entity `IdentityDocument` và không trả ra DTO.
- **Hậu quả nếu không sửa:**
  - Admin khi xem hàng đợi `PendingVerificationDto` không có số CCCD/GPLX để đối chiếu với ảnh chụp, dễ duyệt sai hồ sơ giả mạo hoặc phải mở từng ảnh thủ công, đồng thời không phát hiện được nhiều tài khoản dùng trùng một số CCCD/GPLX.
- **Kết quả mong đợi:** Thêm cột `DocumentNumber` (có migration) vào `IdentityDocument`, lưu sau khi validate và hiển thị trên `IdentityDocumentDto` / `PendingVerificationDto` (che PII khi cần thiết).

---

### `USR-07`: `OnTokenValidated` EF projection kéo 4 `AutoInclude` joins & `OnForbidden` gán nhầm lỗi + sai `Content-Type`
- **Mức độ ưu tiên:** `P2 — Trung bình (Medium)`
- **Module:** `Users`
- **Module liên quan:** `Host (Auth / ProblemDetails)`
- **Vị trí code:**
  - `be/src/Modules/Users/CarRental.Modules.Users/UsersModule.cs:143-152, 181-197`
  - `be/src/Modules/Users/CarRental.Modules.Users/Entities/User.cs:29-38`
  - `be/src/Modules/Users/CarRental.Modules.Users/Data/Configurations/UserConfiguration.cs:83-86`
- **Mô tả lỗi:**
  - Projection trong `OnTokenValidated` tham chiếu các CLR property tính toán (`u.IsIdVerified`, `u.IsDriverLicenseVerified`), buộc EF Core load toàn bộ entity `User` kèm 4 `AutoInclude` LEFT JOIN (`CustomerProfile`, `OwnerProfile`, `IdentityDocuments`, `ExternalLogins`) mỗi khi cache miss.
  - `OnForbidden` trả `users.verification_required` bất cứ khi nào `verified_user != "true"` (kể cả khi user bị chặn vì sai role, ví dụ gọi endpoint `AdminOnly`).
  - `OnForbidden` gán `ContentType = "application/problem+json"` rồi gọi `WriteAsJsonAsync` không truyền `contentType`, khiến header bị ghi đè thành `application/json`.
- **Hậu quả nếu không sửa:**
  - Query xác thực bị chậm và tốn tài nguyên hơn cần thiết; nếu sau này ai đó gỡ `AutoInclude` trên `UserConfiguration`, `IsIdVerified`/`IsDriverLicenseVerified` sẽ âm thầm trả `false` làm hỏng toàn bộ quyền truy cập.
  - Frontend/client nhận thông báo sai ("yêu cầu xác thực CCCD/GPLX") dù lỗi thật là thiếu quyền `Admin`/`Owner`.
- **Kết quả mong đợi:** Dùng `.IgnoreAutoIncludes()` và dịch thẳng điều kiện `u.IdentityDocuments.Any(...)` xuống SQL; kiểm tra đúng nguyên nhân authorization failure trong `OnForbidden`; truyền `contentType: "application/problem+json"` vào `WriteAsJsonAsync`.

---

### `USR-08`: `GetAllUsersAsync` load toàn bộ bảng `users` lên RAM; `GetPendingVerificationsAsync` không phân trang
- **Mức độ ưu tiên:** `P2 — Trung bình (Medium)`
- **Module:** `Users`
- **Module liên quan:** `Host (Storage / Cloudinary)`
- **Vị trí code:**
  - `be/src/Modules/Users/CarRental.Modules.Users/Services/UsersApiService.cs:348-390, 479-507`
- **Mô tả lỗi:** `GetAllUsersAsync` gọi `await _dbContext.Users.AsNoTracking().ToListAsync(ct)` không filter/sort/paging ở SQL, kéo đủ 4 `AutoInclude` joins và tạo signed URL KYC cho **mọi user trong hệ thống**, rồi mới lọc và `Skip`/`Take` trên bộ nhớ. `GetPendingVerificationsAsync` cũng không có phân trang.
- **Hậu quả nếu không sửa:** Khi số lượng user tăng lên vài nghìn, trang quản trị Admin sẽ rất chậm, tốn RAM/CPU đột biến, thậm chí timeout hoặc OOM; việc tạo hàng nghìn signed URL mỗi request cũng gây lag nặng.
- **Kết quả mong đợi:** Đẩy toàn bộ điều kiện `search` (`EF.Functions.ILike`), `role`, `status`, `OrderBy`, `Skip`, `Take`, và `CountAsync` xuống SQL trước khi map DTO và chỉ tạo signed URL cho các bản ghi trên trang hiện tại. Bổ sung phân trang cho `GetPendingVerificationsAsync`.

---

### `USR-09`: `BannedUserCleanupService` là dead code chưa đăng ký & thiếu `BannedAt`
- **Mức độ ưu tiên:** `P2 — Trung bình (Medium)`
- **Module:** `Users`
- **Module liên quan:** Không
- **Vị trí code:**
  - `be/src/Modules/Users/CarRental.Modules.Users/Services/BannedUserCleanupService.cs:11-62`
  - `be/src/Modules/Users/CarRental.Modules.Users/UsersModule.cs:25-58`
- **Mô tả lỗi:** Service không được đăng ký `AddHostedService<BannedUserCleanupService>()`. Bên trong, biến `cutoff = now.AddDays(-30)` được tính nhưng không dùng vì entity `User` không có cột `BannedAt`; code chỉ lấy toàn bộ user bị ban và ghi log placeholder.
- **Hậu quả nếu không sửa:** Gây hiểu nhầm cho team là hệ thống có cơ chế dọn/lưu trữ tài khoản bị ban sau 30 ngày trong khi thực tế không có gì chạy; nếu sau này bật lại mà không sửa sẽ tác động sai cả tài khoản vừa bị ban 1 phút trước.
- **Kết quả mong đợi:** Hoặc xóa class chết này, hoặc bổ sung `BannedAt` vào `User`, lọc `BannedAt <= cutoff`, cài đặt nghiệp vụ archival thực tế và đăng ký `AddHostedService`.

---

### `USR-10`: Lỗi cấu hình EF/DB, xử lý đồng thời, phân quyền profile, thiếu Owner Onboarding & audit
- **Mức độ ưu tiên:** `P2 — Trung bình (Medium)`
- **Module:** `Users`
- **Module liên quan:** `Audit`, `Fleet`, `Bookings`
- **Vị trí code:**
  - `be/src/Modules/Users/CarRental.Modules.Users/Data/Configurations/ExternalLoginConfiguration.cs:13-15`
  - `be/src/Modules/Users/CarRental.Modules.Users/Data/Configurations/RefreshTokenConfiguration.cs:13-20`
  - `be/src/Modules/Users/CarRental.Modules.Users/Data/Configurations/UserActionTokenConfiguration.cs:13-20`
  - `be/src/Modules/Users/CarRental.Modules.Users/Data/Migrations/20261205020634_AddUserAuthFlows.cs:54-70`
  - `be/src/Modules/Users/CarRental.Modules.Users/Services/UsersApiService.cs:137-174`
  - `be/src/Modules/Users/CarRental.Modules.Users/Endpoints/UsersEndpoints.cs:54, 95, 134, 151, 363, 397`
- **Mô tả lỗi:**
  - 3 bảng `ExternalLogin`, `RefreshToken`, `UserActionToken` dùng `Guid.CreateVersion7()` tạo ở client nhưng thiếu `.ValueGeneratedNever()`.
  - `users.refresh_tokens` và `users.user_action_tokens` thiếu FK tới `users(id)`; `refresh_tokens` thiếu index trên `user_id`.
  - `RegisterAsync` không bắt `DbUpdateException` (`UniqueViolation`) khi đăng ký trùng đồng thời; lưu DB 2 lần và publish `EmailVerificationRequestedIntegrationEvent` ngoài transaction.
  - `GET /api/users/{userId}/profile` (`line 397`) chặn Admin dù `PUT /api/users/{userId}/profile` (`line 363`) cho phép Admin.
  - Các method domain Owner Onboarding (`SubmitOwnerOnboarding`, `ApproveOwner`, `RejectOwner`) chưa có HTTP endpoint nào và cũng chưa có `IUsersApi` method.
  - Các endpoint bảo mật `logout`, `reset-password`, `POST/DELETE /me/oauth/{provider}` chưa ghi audit log.
- **Hậu quả nếu không sửa:**
  - Dữ liệu mồ côi trong DB, full table scan khi thu hồi token ở `ResetPasswordAsync`, và lỗi HTTP `500` thay vì `409 Conflict` khi hai request đăng ký trùng chạy cùng lúc.
  - Admin xem hồ sơ người dùng bị `403`, không có luồng đăng ký trở thành Chủ xe qua API thật, và thiếu dấu vết audit khi có sự cố tài khoản.
  - Rủi ro `DbUpdateConcurrencyException` khi thêm child entity client-generated `Guid` (xem lesson L-007/L-009).
- **Kết quả mong đợi:**
  - Bổ sung `.ValueGeneratedNever()`, FK tới `users(id)`, index `refresh_tokens(user_id)`.
  - Bắt `UniqueViolation` trong `RegisterAsync` trả `409`, cho phép Admin gọi `GET /{userId}/profile`, bổ sung endpoint Owner Onboarding (nếu nằm trong phạm vi release) và gắn `IAuditRecorder` cho các thao tác bảo mật.
