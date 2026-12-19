# Bug Fix Implementation Plan

This plan covers all **48 bugs** documented in `bug-report/` across **7 modules** (`Audit`, `Fleet`, `Notifications`, `Reviews`, `Search`, `Support`, `Users`) plus shared infrastructure (`Host`, `BuildingBlocks`).

## 1. Bug Inventory Summary

| Module | Report | P0 (Critical) | P1 (High) | P2 (Medium) | P3 (Low) | Total |
|---|---|---:|---:|---:|---:|---:|
| `Audit` | [audit.md](file:///e:/Code/vehicle-rental-webapp/be/bug-report/audit.md) | 2 | 1 | 2 | 1 | 6 |
| `Fleet` | [fleet.md](file:///e:/Code/vehicle-rental-webapp/be/bug-report/fleet.md) | 2 | 3 | 2 | 0 | 7 |
| `Notifications` | [notifications.md](file:///e:/Code/vehicle-rental-webapp/be/bug-report/notifications.md) | 2 | 1 | 3 | 1 | 7 |
| `Reviews` | [reviews.md](file:///e:/Code/vehicle-rental-webapp/be/bug-report/reviews.md) | 1 | 1 | 3 | 1 | 6 |
| `Search` | [search.md](file:///e:/Code/vehicle-rental-webapp/be/bug-report/search.md) | 0 | 4 | 1 | 0 | 5 |
| `Support` | [support.md](file:///e:/Code/vehicle-rental-webapp/be/bug-report/support.md) | 1 | 3 | 2 | 1 | 7 |
| `Users` | [users.md](file:///e:/Code/vehicle-rental-webapp/be/bug-report/users.md) | 1 | 5 | 4 | 0 | 10 |
| **Total** | | **9** | **18** | **17** | **4** | **48** |

---

## 2. Execution Strategy & Cross-Cutting Principles

1. **Fix by severity phase, then batch EF migrations per module:**
   - Group schema/EF configuration changes so each affected module (`Fleet`, `Notifications`, `Reviews`, `Search`, `Support`, `Users`) gets one clean migration once its entity/config changes are complete, rather than generating conflicting incremental migrations.
2. **Coordinate cross-module contract updates early:**
   - `Fleet.Contracts` (`VehiclePublished` adding `PrimaryImageKey`) feeds `Search` (`SRC-01`) and `Fleet` (`FLT-04`).
   - `Availability.Contracts` (`IAvailabilityApi` batch busy-vehicle query) feeds `Search` (`SRC-01`).
   - `Audit` (`AUD-05`) integrates across `Users`, `Fleet`, `Bookings`, `Handover`, `Support`.
   - `Notifications` (`NTF-05`, `SUP-06`) subscribes to `Bookings`, `Support`, `Handover` events.
3. **Verify every phase with automated tests:**
   - Run `CarRental.BuildingBlocks.Tests`, `CarRental.Modules.Tests`, `CarRental.ArchitectureTests`, and `CarRental.IntegrationTests` after each phase, adding regression tests for all P0/P1 fixes.

---

## 3. Phase 1 — P0 Critical (Security, Data Loss & Broken Core Flows)

### 3.1 `Audit` (`AUD-01`, `AUD-02`)
- **`AUD-01` — Fix `MaskPii` corrupting numbers `>= 10,000,000` (`22P02` audit loss):**
  - Replace raw-JSON regex `\b\d{8,12}\b` in `AuditLogEntry.cs` with `System.Text.Json.Nodes.JsonNode` traversal.
  - Mask **only string values** matching sensitive property names (`cccd`, `cmnd`, `gplx`, `identity*`, `license*`, `email`, `phone*`, `taxCode`, `password`, `token`) or embedded email/phone patterns; never mutate JSON numbers.
  - In `AuditRecorder.SerializeState`, fallback to `JsonSerializer.Serialize(str)` if a raw string is not valid JSON.
- **`AUD-02` — Fix `X-Forwarded-For` spoofing & `varchar(64)` audit evasion:**
  - Configure `UseForwardedHeaders()` with trusted `KnownProxies`/`KnownNetworks` in `Program.cs`.
  - Update `AuditRecorder.ResolveIpAddress` to read `HttpContext.Connection.RemoteIpAddress`, validate with `IPAddress.TryParse`, and fallback to `"0.0.0.0"` if invalid or `> 64` chars.
  - Enforce max-length `128` truncation/validation on `Action`, `EntityName`, `EntityId` in `AuditLogEntry.Record`.

### 3.2 `Fleet` (`FLT-01`, `FLT-02`)
- **`FLT-01` — Fix state machine deadlock after Admin `Unpublish`:**
  - Allow `Vehicle.SubmitForApproval()` when `Status == VehicleStatus.Hidden && HiddenByAdmin == true` (or transition `Unpublish` to `Draft` while keeping `HiddenByAdmin = true` until `Approve` clears it).
  - Fix `FleetEndpoints.cs:249` audit log to record the actual post-unpublish `Status` (`"Hidden"` or `"Draft"` matching the chosen transition).
- **`FLT-02` — Fix anonymous `GET /api/fleet/vehicles/{vehicleId}` leaking unpublished vehicles:**
  - Restrict the public endpoint to return only `Status == Published && !HiddenByAdmin`, unless the authenticated caller is the vehicle's `Owner` or an `Admin`; otherwise return `404 Not Found`.
  - Keep `IFleetApi.GetVehicleSummaryAsync` unfiltered for internal in-process callers (e.g., `Bookings`).

### 3.3 `Notifications` (`NTF-01`, `NTF-02`)
- **`NTF-01` — Add InApp inbox persistence & REST API:**
  - Add `IsRead` (`bool`) and `ReadAt` (`DateTimeOffset?`) to `Notification` entity + EF configuration.
  - Implement `NotificationsEndpoints`:
    - `GET /api/notifications` (paged, ordered newest first, optional unread filter)
    - `GET /api/notifications/unread-count`
    - `PUT /api/notifications/{id}/read` (enforce `notification.UserId == callerId` against IDOR)
    - `PUT /api/notifications/read-all`
  - Map `NotificationsEndpoints` in `Program.cs`.
- **`NTF-02` — Decouple multi-channel & multi-recipient consumers from Email failures:**
  - Reorder/isolate channel dispatch in `TicketResolvedConsumer` and the 9 other multi-channel consumers (`PaymentSucceededConsumer`, `BookingConfirmedConsumer`, `BookingCancelledConsumer`, `BookingRejectedConsumer`, `BookingExpiredConsumer`, `LatePaymentReceivedConsumer`, `PaymentFailedConsumer`, `PaymentRefundedConsumer`, `VehicleUnpublishedConsumer`):
    - Dispatch `InApp` first (or dispatch per-channel/per-recipient commands via Wolverine) so an unconfigured/failing SMTP server never delays `InApp` or sends Owner notifications to the DLQ.

### 3.4 `Reviews` (`REV-01`)
- **`REV-01` — Fix `BookingCompletedHandler` not discovered by Wolverine:**
  - Change `BookingCompletedHandler` from `internal sealed class` to `public sealed class` and add `[WolverineHandler]` (and/or `opts.Discovery.IncludeType<BookingCompletedHandler>()` in `WolverineExtensions.cs`).
  - Add an integration test publishing `BookingCompleted` through `IMessageBus` to verify `ReviewableBooking` creation end-to-end.

### 3.5 `Support` (`SUP-01`)
- **`SUP-01` — Validate & persist `SupportTicket` before calling `Payments`:**
  - In `SupportApiService.OpenAsync`, validate inputs and execute `SupportTicket.Open(...)` + persist before calling `_paymentsApi.FreezeDepositAsync(...)` (with compensation/rollback if freeze fails, or event-driven coordination).
  - In `SupportApiService.ResolveAsync`, validate `ticket.Status != Resolved`, `request.Note`, and `adminId` and apply `ticket.Resolve(...)` before calling `_paymentsApi.SettleDepositAsync(...)`.

### 3.6 `Users` (`USR-01`)
- **`USR-01` — Fix KYC `StorageKey` IDOR & stuck `Rejected` resubmission:**
  - Remove client-supplied `StorageKey` or strictly enforce `identity/{userId:N}/` prefix + storage existence check in `VerifyIdAsync` and `VerifyDriverLicenseAsync`.
  - Delete the previous storage object after `SaveChangesAsync` succeeds when replacing a document.
  - Return `400 Bad Request` if resubmitting a `Rejected` document without a new uploaded file.

---

## 4. Phase 2 — P1 High (Auth Hardening, Concurrency, Search Performance & Core Logic)

### 4.1 `Users` (`USR-02` – `USR-06`)
- **`USR-02`:** Validate email format, normalize & validate phone numbers via `BuildingBlocks.PhoneNumber` in both `RegisterAsync` and `LoginAsync`, and enforce password complexity in `RegisterAsync` and `ResetPasswordAsync`.
- **`USR-03`:** Revoke all active DB `RefreshTokens` in `BanAsync`; forbid self-ban and banning `Admin` accounts; persist `adminId`/`reason` (if needed); unify `tokens_valid_after` precision (Unix milliseconds / consistent comparison) across `RedisTokenRevocationStore`, `InMemoryTokenRevocationStore`, and `UsersModule.OnTokenValidated`.
- **`USR-04`:** Return `401 Unauthorized` for invalid/expired refresh tokens; implement refresh-token reuse detection (when `RevokedAt != null`, revoke all active refresh tokens for `existing.UserId`); pass `callerId` into `LogoutAsync`, verify `existing.UserId == callerId`, and propagate `Result` in `UsersEndpoints`.
- **`USR-05`:** Validate Google `id_token` locally via JWKS + `JwtSecurityTokenHandler` (checking signature, `iss`, `aud`, `exp`); fail closed when `AllowedRedirectUris` is empty; prevent OAuth account pre-hijacking on unverified password accounts; check `identity.EmailVerified` and `user.EnsureCanAuthenticate()` in `LinkOAuthProviderAsync`.
- **`USR-06`:** Add `DocumentNumber` column to `IdentityDocument`, persist validated CCCD/GPLX numbers, and expose (appropriately masked) on `IdentityDocumentDto` / `PendingVerificationDto`.

### 4.2 `Fleet` (`FLT-03`, `FLT-04`, `FLT-05`)
- **`FLT-03`:** Re-enable `.IsRowVersion()` concurrency token on `Vehicle.Version` (`xmin`), map `DbUpdateConcurrencyException` to `409 Conflict`, and clean up/document empty migration `20261110152034_TestFleetVersionMapping`.
- **`FLT-04`:** Guard `Vehicle.UpdateDetails`, `AddImage`, `RemoveImage`, `SetPrimaryImage` so edits are only allowed in `Draft`/`Hidden` (or require re-approval); add `PrimaryImageKey` to `VehiclePublished` and publish `Search` sync when primary image changes on a `Published` vehicle; catch/log/retry storage deletion failures in `RemoveImageAsync` after DB commit instead of failing the HTTP response.
- **`FLT-05`:** Call `await InvalidateVehicleSummaryAsync(vehicleId, ct);` inside `ExecuteOwnerVehicleActionAsync`.

### 4.3 `Search` (`SRC-01` – `SRC-04`)
- **`SRC-01`:** Add `PrimaryImageKey` to `VehiclePublished` and `VehicleSearchDocument`, and resolve `PrimaryImageUrl` via `IImageStorage` in `SearchApiService.ToDto`. Add optional `StartTime`/`EndTime` to `VehicleSearchRequest` and batch-filter busy vehicles via `IAvailabilityApi` (bypassing/separating cache for date-filtered queries).
- **`SRC-02`:** Add `.ValueGeneratedNever()` to `VehicleSearchDocument.Id`; migrate coordinates to PostGIS `geography(Point, 4326)` + GiST index (`ST_DWithin` / `ST_Distance`); replace full-table `ToListAsync()` with SQL `CountAsync()` + `.Skip().Take()`; add partial composite index on `(vehicle_type, transmission, seats, price_from, average_rating DESC)` and `pg_trgm` GIN index for `brand`/`model`; fix `GeoPoint.GetBoundingBox` antimeridian/pole edge cases.
- **`SRC-03`:** Parse/validate `Transmission` case-insensitively against `TransmissionType`; normalize `Transmission` (lowercase) and decimals (`G29`) in `SearchCacheKeys.BuildQueryKey`; update test seeds from `"Automatic"` to `"Auto"`/`"Manual"`.
- **`SRC-04`:** Change LWW checks from `<` to `<=` (with `EventId` tie-break if needed); route `VehicleUnpublished` and `RatingSummaryUpdated` to `"search-events"` in `WolverineExtensions.cs`; replace `static SemaphoreSlim` with PostgreSQL `INSERT ... ON CONFLICT DO UPDATE` upsert.

### 4.4 `Support` (`SUP-02`, `SUP-03`, `SUP-04`)
- **`SUP-02`:** Check if the booking has an active deposit (`Held`/`Frozen`) before freezing/settling; allow opening and resolving tickets for `0 VND`, unpaid, or post-48h auto-released bookings without failing with `404 payment.deposit_not_found`.
- **`SUP-03`:** Re-enable `.IsRowVersion()` / `.IsConcurrencyToken(true)` on `SupportTicket.Version` (`xmin`), map `DbUpdateConcurrencyException` to `409 Conflict`, and clean up empty migration `20261110152003_TestSupportVersionMapping`.
- **`SUP-04`:** Add Admin ticket queue endpoint (`GET /api/support/admin/tickets`) and expand `GetMyTicketsAsync` to include tickets where the caller is the booking counterparty (via `CounterpartyId` or `IBookingsApi`).

### 4.5 `Reviews`, `Notifications` & `Audit` (`REV-02`, `NTF-03`, `AUD-03`)
- **`REV-02`:** Add integer `RatingSum` column to `RatingSummary` (or recompute from `Published` reviews) so `AverageRating = Math.Round((decimal)RatingSum / TotalReviews, 2, MidpointRounding.AwayFromZero)` never drifts above `5.00`.
- **`NTF-03`:** Preserve `ex.Message` in `NotificationDeliveryService` (truncated to `1000` chars in `Notification.MarkFailed`); catch `TaskCanceledException ex when (!ct.IsCancellationRequested)` in `TwilioSmsDeliveryProvider`.
- **`AUD-03`:** Validate parameters at `AuditEndpoints` (`/entity`, `/actor`) returning `400 ProblemDetails`, and add `page`/`pageSize` (`1–100`) pagination using `GetPagedAsync`.

---

## 5. Phase 3 — P2 Medium (Pagination, Missing Endpoints, Validation, DB Constraints & Audit)

- **`Audit` (`AUD-04`, `AUD-05`):**
  - `AUD-04`: Validate `page`/`pageSize` (`400`), validate `from <= to` (`400`), map results to `AuditLogEntryDto` in `Audit.Contracts`, and return `ProblemDetails` on `404`.
  - `AUD-05`: Add `IAuditRecorder.ExecuteWithAuditAsync` to sensitive endpoints in `Users` (`logout`, `reset-password`, `POST/DELETE /me/oauth/{provider}`), `Handover`, `Bookings` (approve/reject/cancel/owner-cancel), `Support` (`POST /tickets`), and `Fleet` (Owner actions).
- **`Fleet` (`FLT-06`, `FLT-07`):**
  - `FLT-06`: Add `GET /api/fleet/vehicles/pending` (Admin queue) and `DELETE /api/fleet/vehicles/{id}` (`Draft` with no bookings).
  - `FLT-07`: Add `.ValueGeneratedNever()` on `VehicleBrand`/`VehicleModel`, case-insensitive unique index `(brand_id, lower(name))`, internal FKs, `DbUpdateException` → `409` handling, batch brand/model loading in `RefreshVehicleSearchDocumentsAsync`, required `reason` on `Reject`/`Unpublish`, `PlateNumber <= 32` validation, owner status/role check on `CreateVehicleAsync`, and fix `UpdateModelAsync` error code.
- **`Notifications` (`NTF-04`, `NTF-05`, `NTF-06`):**
  - `NTF-04`: Skip `IUsersApi.GetContactAsync` for `InApp` notifications.
  - `NTF-05`: Notify `OwnerId` in `BookingCancelledConsumer`, and add consumers for `TicketOpened`, `BookingCompleted`, and `HandoverConfirmed`.
  - `NTF-06`: Add `Subject` (or template key) to `Notification`; log warnings/persist errors for transactional emails when SMTP is unconfigured outside Development; handle `Push` stub cleanly.
- **`Reviews` (`REV-03`, `REV-04`, `REV-05`):**
  - `REV-03`: Validate `Content <= 2000` and `ModerationReason <= 500` in domain/validator (`400`).
  - `REV-04`: Map unique `IX_reviews_booking_id` violation to `409` (`AlreadyReviewed`) and handle `DbUpdateConcurrencyException` on `RatingSummary`.
  - `REV-05`: Change `ReviewsErrors.Unauthorized` to `Error.Forbidden` (`403`); add `GET /api/reviews/{reviewId}` or fix `Location` header.
- **`Search` (`SRC-05`):**
  - Add `&& document.Location != null` to `VisibleExpression`, remove redundant `AddScoped<SearchEventHandlers>()`, and deduplicate `<ProjectReference>` entries in `CarRental.Modules.Search.csproj`.
- **`Support` (`SUP-05`, `SUP-06`):**
  - `SUP-05`: Validate max lengths (`Content <= 4000`, `AttachmentKey <= 500`, `ResolutionNote <= 2000`), add evidence upload endpoint via `IImageStorage`, and audit `POST /tickets`.
  - `SUP-06`: Consume `TicketOpened` in `Notifications` (shared with `NTF-05`).
- **`Users` (`USR-07`, `USR-08`, `USR-09`, `USR-10`):**
  - `USR-07`: Use `.IgnoreAutoIncludes()` + SQL `u.IdentityDocuments.Any(...)` in `OnTokenValidated`; fix `OnForbidden` error attribution and `contentType: "application/problem+json"`.
  - `USR-08`: Push filtering, sorting, and `Skip`/`Take`/`CountAsync` down to SQL in `GetAllUsersAsync`; add pagination to `GetPendingVerificationsAsync`.
  - `USR-09`: Remove the unused `BannedUserCleanupService` (decision: do not add `BannedAt` or an archival job in this fix pass).
  - `USR-10`: Add `.ValueGeneratedNever()` on `ExternalLogin`, `RefreshToken`, `UserActionToken`; add missing FKs and `refresh_tokens(user_id)` index; handle `UniqueViolation` (`409`) and transactional event publishing in `RegisterAsync`; allow Admin on `GET /api/users/{userId}/profile`; defer Owner Onboarding endpoints to a separate feature.

---

## 6. Phase 4 — P3 Low & Cleanup

- **`AUD-06`:** Remove unused `IAuditedAction`, `AuditedAction`, and `IAuditRecorder.RecordAsync(IAuditedAction, ...)` (and update the single unit test referencing it).
- **`NTF-07`:** Configure explicit Development `Cors:AllowedOrigins` with `AllowCredentials()` in `Program.cs` / `appsettings.Development.json` so SignalR negotiate works seamlessly.
- **`REV-06`:** Fix `Restore` audit `afterState` to `ReviewStatus.Published.ToString()`; move `PUT /api/reviews/{reviewId}/hide` `reason` from query string to JSON body `{ Reason }`.
- **`SUP-07`:** Fix `StartReviewTicket` audit `afterState` to `TicketStatus.InProgress.ToString()`; add `.IgnoreAutoIncludes()` (or summary DTO projection) in `GetMyTicketsAsync`.

---

## 7. Migration & Verification Plan

1. **EF Core Migrations (one consolidated migration per modified module):**
   - `Notifications`: `IsRead`, `ReadAt`, `Subject`
   - `Reviews`: `RatingSum` on `rating_summaries`
   - `Search`: PostGIS `geography(Point, 4326)`, `PrimaryImageKey`, partial & `pg_trgm` indexes (ensure `pg_trgm` extension)
   - `Fleet`: `xmin` concurrency token, generated normalized-name columns and unique indexes, `VehicleBrand`/`VehicleModel` and `Vehicle` internal FKs
   - `Support`: `xmin` concurrency token and persisted `CounterpartyId`
   - `Users`: `DocumentNumber`, FKs & `refresh_tokens(user_id)` index
   - `Reviews`: `RatingSum`, backfilled from published reviews before relying on the new aggregate field
2. **Automated Verification:**
   - `dotnet build CarRental.slnx`
   - `dotnet test tests/CarRental.BuildingBlocks.Tests`
   - `dotnet test tests/CarRental.ArchitectureTests`
   - `dotnet test tests/CarRental.Modules.Tests`
   - `dotnet test tests/CarRental.IntegrationTests` (with new regression tests for `AUD-01`, `AUD-02`, `FLT-01`, `FLT-02`, `NTF-01`, `NTF-02`, `REV-01`, `REV-02`, `SRC-01`–`SRC-04`, `SUP-01`, `SUP-02`, `USR-01`–`USR-06`).

---

## 8. Decisions & Deferred Contract Work

1. **`USR-01` (KYC upload contract):** Keep the `StorageKey`-based submission contract with user-specific `identity/{userId:N}/` prefix validation. The API also supports private multipart upload; keep both paths compatible.
2. **`REV-06` (`PUT /api/reviews/{reviewId}/hide`):** Temporarily support both the JSON body and legacy query-string `reason`; conflicting values are rejected. Migrate callers to the JSON body and remove query support in a follow-up.
3. **`USR-09` (`BannedUserCleanupService`):** Remove the unused service; do not add `BannedAt` or an archival job in this fix pass.
4. **`USR-10` (Owner Onboarding endpoints):** Defer `SubmitOwnerOnboarding` / `ApproveOwner` / `RejectOwner` to a separate feature. Continue with the remaining `USR-10` persistence and registration fixes in this pass.

---

## 9. Current Continuation Checkpoint

Based on the latest implementation and verification:

| Workstream | Status |
|---|---|
| Phase 1 — P0 | Done as previously reported |
| Phase 2 — P1 | Done as previously reported |
| Phase 3 — P2 | Implementation and module tests substantially complete; final full-suite verification remains |
| Phase 4 — P3 | `AUD-06` removed; `NTF-07` CORS configuration and `SUP-07` query/audit fixes are present; `REV-06` supports body and legacy query string temporarily |
| EF migrations | Generated for Fleet, Notifications, Reviews, Search, Support, and Users; idempotent SQL generated and reviewed; not applied to a database |

### Remaining verification

1. Run final Release build and the BuildingBlocks, Architecture, and Modules test projects. Integration tests need Docker/services; the earlier integration run was blocked by Docker connectivity.
2. Resolve `REV-06` follow-up: migrate any external frontend caller to `{ "reason": "..." }`, then remove the legacy query-string path in a coordinated release.
3. Apply the six migrations to a clean database and a database at the current baseline, then verify the generated backfill, extension, constraints, and indexes. Fleet and Users migrations fail with explicit diagnostics if existing data has duplicate normalized names or orphaned token/FK references.
4. Keep the existing empty Fleet/Support test migrations in history; do not delete migrations that may already be applied. Update this inventory after database-backed verification.
