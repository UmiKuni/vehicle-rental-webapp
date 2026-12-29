# Frontend Error Code Mapping Guide (All Backend Modules)

This document catalogs every structured `errorCode` returned by the backend (global middleware, shared `BuildingBlocks`, and all 13 modules) so the frontend can replace generic/hardcoded catch messages with accurate, user-friendly UX.

> **Status snapshot:** Centralized mapping is implemented in [fe/src/shared/lib/error-messages.ts](../../fe/src/shared/lib/error-messages.ts) and wired into `getErrorMessage()` in [fe/src/shared/lib/query-client.ts](../../fe/src/shared/lib/query-client.ts). Caller cleanup has been applied to `HandoverPage.tsx` (auto-reloads on `handover.already_exists`, `handover.concurrent_confirmation`, `handover.already_confirmed`, and `handover.immutable`), `BookingPaymentPage.tsx`, `ProfileEditPage.tsx`, and `BookingModal.tsx`.

---

## 1. Backend Error Contract (RFC 9457 `ProblemDetails`)

All errors return `Content-Type: application/problem+json` with:

```json
{
  "type": "about:blank",
  "title": "Resource Conflict",
  "status": 409,
  "detail": "Pickup handover cannot be started more than 2 hours before the scheduled start time.",
  "errorCode": "handover.pickup_too_early",
  "errors": {
    "FieldName": ["Field-specific validation message"]
  }
}
```

- `errorCode` is the **stable machine key** — branch UX logic (toast vs inline banner vs redirect vs retry button) on `errorCode`, never on `detail` text.
- `errors` is only present on FluentValidation `400` responses from `ValidationEndpointFilter` (and `HandoverEndpoints` photo JSON upload).
- `Retry-After` HTTP header is included on `429 rate_limit.exceeded` responses.
- `409 Conflict` is used for **business-state conflicts** (e.g., `handover.pickup_too_early`, `booking.invalid_state`), **not just** duplicate rows or concurrency races — because `ResultHttpExtensions.ToProblemResult` has no `422` mapping.

### `ErrorType` → HTTP Status Mapping

Defined in `be/src/Shared/CarRental.BuildingBlocks/Results/ResultHttpExtensions.cs`:

| `ErrorType` | HTTP Status | Default `title` |
|---|---|---|
| `Validation` | `400` | `Validation Error` |
| `Unauthorized` | `401` | `Unauthorized` |
| `Forbidden` | `403` | `Forbidden` |
| `NotFound` | `404` | `Resource Not Found` |
| `Conflict` | `409` | `Resource Conflict` |
| `ExternalFailure` | `502` | `Bad Gateway` |
| `Internal` | `500` | `Internal Server Error` |

---

## 2. Recommended Frontend UX Actions

| Action tag | What the FE should do |
|---|---|
| `field` | Highlight the matching input using `errors[field]` or inline form message. |
| `toast` | Show a dismissible error toast/banner with the friendly message. |
| `retry` | Show a **Retry** button (optimistic concurrency, Redis lock busy, transient 429/5xx/502). |
| `reload` | Reload the current resource state so the user sees the latest status before acting again. |
| `redirect` | Navigate or link to the relevant action (login, verification, payment, booking detail, etc.). |
| `fallback` | Safe to display `problem.detail` directly, with a generic fallback if empty. |

---

## 3. Global, Middleware & Shared Errors

### 3.1 HTTP Middleware & Validation Filter

Sources:
- `be/src/Host/CarRental.Api/Infrastructure/ExceptionHandling/ApiExceptionHandlingMiddleware.cs`
- `be/src/Host/CarRental.Api/Infrastructure/RateLimiting/RateLimitingMiddleware.cs`
- `be/src/Shared/CarRental.BuildingBlocks/Validation/ValidationEndpointFilter.cs`

| `errorCode` | HTTP | Backend `detail` | Suggested FE Message | UX Action |
|---|---|---|---|---|
| `auth.unauthorized` | 401 | Authentication is required or invalid. | Your session has expired. Please sign in again. | `redirect` → login |
| `rate_limit.exceeded` | 429 | Rate limit exceeded. Please retry later. | Too many requests. Please wait a moment and try again. (Respect `Retry-After` header.) | `retry` |
| `concurrency.conflict` | 409 | The resource was modified by another request. Please retry. | This item was updated elsewhere. Refresh and try again. | `reload` / `retry` |
| `domain.error` | 400 | *(varies by `DomainException`)* | Use `detail`, or "This action could not be completed with the current data." | `toast` / `fallback` |
| `server.unhandled_error` | 500 | *(generic internal error)* | Something went wrong on our side. Please try again later. | `retry` |
| `request.unsupported_media_type` | 415 | Unsupported Content-Type. Expected application/json. | Invalid request format. Please try again or contact support. | `toast` |
| `request.missing_body` | 400 | A valid JSON request body is required. | Required information is missing. Please check the form and retry. | `toast` |
| `request.bad_request` | 400 | *(dev message or generic malformed request)* | The request could not be processed. Please check your input. | `toast` |
| `validation.invalid_json` | 400 | Invalid JSON payload. *(also returned by `HandoverEndpoints`)* | The submitted data could not be read. Please refresh and try again. | `toast` |
| `validation.null_request` | 400 | Request body is required. *(also returned by `HandoverEndpoints`)* | Required information is missing. Please check the form and retry. | `toast` |
| `validation.failed` | 400 | *(first FluentValidation error)* | Display `errors` per field, falling back to `detail`. | `field` |

### 3.2 Shared Value Objects (`CarRental.BuildingBlocks.Domain`)

These surface as `400` via `ApiExceptionHandlingMiddleware` when a `DomainException` escapes a handler:

| `errorCode` | HTTP | Backend `detail` | Suggested FE Message | UX Action |
|---|---|---|---|---|
| `address.invalid_line` | 400 | Address line is required. | Please enter a street address. | `field` |
| `address.invalid_city` | 400 | City is required. | Please select or enter a city. | `field` |
| `datetime_range.invalid_range` | 400 | End date must be strictly after start date. *(also used in `PricingRequestValidators`)* | Return date/time must be after pickup date/time. | `field` |
| `file_reference.invalid_storage_key` | 400 | Storage key is required. | The uploaded file reference is missing. Please re-upload the file. | `toast` |
| `file_reference.invalid_size` | 400 | File size cannot be negative. | The selected file appears invalid. Please choose another file. | `toast` |
| `file_reference.private_url_forbidden` | 400 | Private files cannot store persistent public URLs. | Unable to attach this private file. Please re-upload it. | `toast` |
| `geopoint.invalid_latitude` | 400 | Latitude must be between -90 and 90 degrees. | Selected map location is invalid. Please pick a point on the map again. | `field` |
| `geopoint.invalid_longitude` | 400 | Longitude must be between -180 and 180 degrees. | Selected map location is invalid. Please pick a point on the map again. | `field` |
| `money.negative_amount` | 400 | Money amount cannot be negative. | Amount cannot be negative. | `field` |
| `money.invalid_currency` | 400 | Currency code cannot be empty / must be exactly 3 characters. | Please use a valid 3-letter currency code (e.g., VND, USD). | `field` |
| `money.negative_result` | 400 | Subtraction would result in a negative amount. | Discount or deduction cannot exceed the total amount. | `field` |
| `money.negative_multiplier` | 400 | Multiplier cannot be negative. | Value cannot be negative. | `field` |
| `money.negative_percentage` | 400 | Percentage cannot be negative. | Percentage cannot be negative. | `field` |
| `money.currency_mismatch` | 400 | Cannot perform operations across different currencies. | All amounts must use the same currency. | `toast` |
| `phone_number.empty` | 400 | Phone number cannot be empty. | Please enter a phone number. | `field` |
| `phone_number.invalid_format` | 400 | Phone number is not a valid international format. | Enter a valid phone number (e.g., `+84...`). | `field` |
| `rating.out_of_range` | 400 | Rating must be between 1 and 5 stars. | Please select a rating between 1 and 5 stars. | `field` |

### 3.3 Storage (`StorageErrors`)

Source: `be/src/Shared/CarRental.BuildingBlocks/Storage/StorageErrors.cs`

| `errorCode` | HTTP | Status | Suggested FE Message | UX Action |
|---|---|---|---|---|
| `storage.invalid_file_signature` | 400 | **Mapped** | *(Already handled in `query-client.ts`)* | `field` |
| `storage.empty_stream` | 400 | Unmapped | The selected file is empty. Please choose another file. | `field` |
| `storage.file_too_large` | 400 | Unmapped | This file is too large. Please upload a smaller file. *(or parse max bytes from `detail`)* | `field` |
| `storage.unsupported_content_type` | 400 | Unmapped | Unsupported file format. Choose a valid JPG, PNG, WEBP, or PDF file. | `field` |
| `storage.invalid_folder` | 400 | Unmapped | Upload destination is invalid. Please refresh and try again. | `toast` |
| `storage.invalid_storage_key` | 400 | Unmapped | The file reference is invalid. Please re-upload the file. | `toast` |
| `storage.private_transform_not_supported` | 400 | Unmapped | Image preview transformation is not available for private files. | `toast` |
| `storage.upload_failed` | 502 | Unmapped | Upload failed due to a storage issue. Please try again. | `retry` |
| `storage.delete_failed` | 502 | Unmapped | Could not remove the file right now. Please try again. | `retry` |
| `storage.url_generation_failed` | 502 | Unmapped | Could not load the file link. Please refresh and retry. | `retry` |

---

## 4. Module-by-Module Error Codes

### 4.1 Audit

Sources:
- `be/src/Modules/Audit/CarRental.Modules.Audit/Errors/AuditErrors.cs`
- `be/src/Modules/Audit/CarRental.Modules.Audit/Endpoints/AuditEndpoints.cs`
- `be/src/Modules/Audit/CarRental.Modules.Audit/Data/AuditDbContext.cs`

| `errorCode` | HTTP | Backend `detail` | Suggested FE Message | UX Action |
|---|---|---|---|---|
| `audit.invalid_paging` | 400 | Page must be >= 1 and pageSize must be between 1 and 100. *(reused across 3 endpoints)* | Invalid pagination settings. Resetting to page 1. | `toast` |
| `audit.invalid_date_range` | 400 | `'from'` must be less than or equal to `'to'`. | Start date must be on or before end date. | `field` |
| `audit.invalid_entity` | 400 | Entity name and entity ID must not be empty. | Both entity type and entity ID are required to filter. | `field` |
| `audit.empty_actor_id` | 400 | Actor ID must not be empty. | Please provide a valid actor ID. | `field` |
| `audit.empty_event_id` | 400 | Audit event ID must not be empty. | Internal audit error. Please try again. | `toast` |
| `audit.empty_timestamp` | 400 | Audit timestamp must be provided explicitly. | Internal audit error. Please try again. | `toast` |
| `audit.empty_action` | 400 | Action must not be empty. | Internal audit error. Please try again. | `toast` |
| `audit.empty_entity_name` | 400 | Entity name must not be empty. | Internal audit error. Please try again. | `toast` |
| `audit.empty_entity_id` | 400 | Entity ID must not be empty. | Internal audit error. Please try again. | `toast` |
| `audit.action_too_long` | 400 | Action must not exceed 128 characters. | Action value is too long (max 128 characters). | `toast` |
| `audit.entity_name_too_long` | 400 | Entity name must not exceed 128 characters. | Entity name is too long (max 128 characters). | `toast` |
| `audit.entity_id_too_long` | 400 | Entity ID must not exceed 128 characters. | Entity ID is too long (max 128 characters). | `toast` |
| `audit.append_only` | 400 | Audit log entries cannot be modified or deleted. | Audit logs are read-only and cannot be edited or deleted. | `toast` |

### 4.2 Availability

Source: `be/src/Modules/Availability/CarRental.Modules.Availability/Errors/AvailabilityErrors.cs`

| `errorCode` | HTTP | Backend `detail` | Suggested FE Message | UX Action |
|---|---|---|---|---|
| `availability.invalid_vehicle` | 400 | Vehicle ID is required. | Please select a vehicle first. | `toast` |
| `availability.invalid_booking` | 400 | Booking ID is required. | Missing booking reference. Please reload the page. | `toast` |
| `availability.invalid_range` | 400 | Time range is required. | Please select both start and end date/time. | `field` |
| `availability.past_date` | 400 | Time range must start in the future. | Choose a start time in the future. | `field` |
| `availability.range_too_large` | 400 | Calendar query date range cannot exceed 180 days. | You can view up to 180 days of calendar availability at a time. | `field` |
| `availability.invalid_block_type` | 400 | Only OwnerBlocked or Maintenance blocks are allowed. | Choose either "Owner Blocked" or "Maintenance" as the block reason. | `field` |
| `availability.invalid_entry_type` | 400 | Only owner or maintenance blocks can be unblocked directly. | Booking entries cannot be removed manually from the calendar. | `toast` |
| `availability.reason_too_long` | 400 | Reason must not exceed 500 characters. | Reason must be 500 characters or fewer. | `field` |
| `availability.not_calendar_owner` | 403 | Only the vehicle owner can manage this calendar. | You don't have permission to edit this vehicle's calendar. | `toast` |
| `availability.hold_not_found_or_expired` | 404 | Active hold for booking was not found or has expired. | Your reservation hold has expired. Please start a new booking. | `reload` / `redirect` |
| `availability.entry_not_found` | 404 | Calendar entry not found. | This calendar block no longer exists. Refreshing your calendar. | `reload` |
| `availability.slot_unavailable` | 409 | The requested time slot is not available. | These dates are no longer available. Please choose different dates. | `reload` |
| `availability.concurrent_operation` | 409 | Vehicle calendar is busy due to a concurrent operation. Please retry. | The calendar is updating right now. Please try again in a moment. | `retry` |

### 4.3 Bookings

Source: `be/src/Modules/Bookings/CarRental.Modules.Bookings/Errors/BookingsErrors.cs`

| `errorCode` | HTTP | Status | Suggested FE Message | UX Action |
|---|---|---|---|---|
| `booking.incompatible_driver_license` | 400 | **Mapped** | *(Already handled in `BookingModal.tsx` — also consider adding to global map)* | `redirect` → profile license |
| `booking.invalid_customer` | 400 | Unmapped | Please sign in again to place a booking. | `redirect` → login |
| `booking.invalid_owner` | 400 | Unmapped | Vehicle owner information is missing. Please refresh and retry. | `toast` |
| `booking.invalid_vehicle` | 400 | Unmapped | Please select a valid vehicle. | `toast` |
| `booking.customer_is_owner` | 400 | Unmapped | You cannot book your own vehicle. | `toast` |
| `booking.invalid_period` | 400 | Unmapped | Please select both pickup and return times. | `field` |
| `booking.start_in_past` | 400 | Unmapped | Pickup time must be in the future. | `field` |
| `booking.start_too_soon` | 400 | Unmapped | Pickup time must be at least 15 hours from now. | `field` |
| `booking.invalid_duration` | 400 | Unmapped | Return time must be after pickup time. | `field` |
| `booking.duration_too_short` | 400 | Unmapped | Rental duration must be at least 4 hours. | `field` |
| `booking.too_far_in_advance` | 400 | Unmapped | You can book up to 30 days in advance. | `field` |
| `booking.invalid_location` | 400 | Unmapped | Please enter a pickup location. | `field` |
| `booking.missing_line_items` | 400 | Unmapped | Price breakdown could not be generated. Please retry. | `retry` |
| `booking.missing_rent_item` | 400 | Unmapped | Rental price information is missing. Please refresh the quote. | `reload` |
| `booking.missing_deposit_item` | 400 | Unmapped | Security deposit information is missing. Please refresh the quote. | `reload` |
| `booking.missing_policy` | 400 | Unmapped | Cancellation policy is missing. Please refresh and retry. | `reload` |
| `booking.invalid_admin` | 400 | Unmapped | Admin credentials are required for this action. | `toast` |
| `booking.invalid_fee` | 400 | Unmapped | Over-km fee amount must be greater than 0. | `field` |
| `booking.reason_required` | 400 | Unmapped | Please enter a reason to continue. | `field` |
| `booking.invalid_status_filter` | 400 | Unmapped | Invalid status filter selected. Resetting filter. | `toast` |
| `booking.invalid_penalty_party` | 400 | Unmapped | Select Customer, Owner, or None for the penalty party. | `field` |
| `booking.invalid_rental_purpose` | 400 | Unmapped | Choose a valid rental purpose. | `field` |
| `booking.purpose_note_required` | 400 | Unmapped | Please describe your rental purpose when choosing "Other". | `field` |
| `booking.purpose_note_too_long` | 400 | Unmapped | Purpose note must be 500 characters or fewer. | `field` |
| `booking.customer_not_eligible` | 400 | Unmapped | Show `detail` (contains the specific eligibility reason, e.g., banned/unverified). | `fallback` |
| `booking.not_owner` | 403 | Unmapped | Only the vehicle owner can perform this action. | `toast` |
| `booking.not_customer` | 403 | Unmapped | Only the renter can cancel this booking. | `toast` |
| `booking.not_participant` | 403 | Unmapped | You don't have permission to view this booking. | `redirect` |
| `booking.not_found` | 404 | Unmapped | This booking could not be found. | `redirect` → bookings list |
| `booking.trip_in_progress` | 409 | Unmapped | You cannot cancel a trip that has already started. Contact support for help. | `reload` |
| `booking.over_km_requires_completed` | 409 | Unmapped | Over-km fees can only be added after the trip is completed. | `reload` |
| `booking.vehicle_not_published` | 409 | Unmapped | This vehicle is currently unavailable for booking. | `reload` |
| `booking.not_yet_expired` | 409 | Unmapped | This booking has not reached its expiration deadline yet. | `reload` |
| `booking.already_started` | 409 | Unmapped | This booking's start time has already passed, so it can no longer be approved. | `reload` |
| `booking.hold_expired` | 409 | Unmapped | The reservation hold has expired, so this booking can no longer be approved. | `reload` |
| `booking.pickup_too_early` | 409 | Unmapped | Trip cannot be started more than 2 hours before the scheduled pickup time. | `toast` |
| `booking.window_expired` | 409 | Unmapped | The scheduled rental period has already ended, so this trip cannot be started. | `reload` |
| `booking.invalid_state` | 409 | Unmapped | Show `detail` (includes expected vs current status), then refresh booking. | `reload` |
| `booking.terminal_state` | 409 | Unmapped | This booking is already finalized and can no longer be modified. | `reload` |
| `booking.concurrent_modification` | 409 | Unmapped | This booking was just updated elsewhere. Refresh and try again. | `reload` |

### 4.4 Fleet

Sources:
- `be/src/Modules/Fleet/CarRental.Modules.Fleet/Errors/FleetErrors.cs`
- `be/src/Modules/Fleet/CarRental.Modules.Fleet/Services/FleetApiService.cs`

| `errorCode` | HTTP | Backend `detail` / Note | Suggested FE Message | UX Action |
|---|---|---|---|---|
| `fleet.invalid_paging` | 400 | Page >= 1 and page size 1–100. | Invalid pagination settings. Resetting to page 1. | `toast` |
| `fleet.invalid_sort` | 400 | Sort by must be plate, vehicle, or address. | Sort by must be plate, vehicle, or address. | `toast` |
| `fleet.invalid_sort_direction` | 400 | Sort direction must be asc or desc. | Sort direction must be ascending or descending. | `toast` |
| `fleet.invalid_owner` | 400 | Owner ID is required. | Owner account information is missing. Please sign in again. | `toast` |
| `fleet.invalid_plate` | 400 | Plate number cannot be empty. | Please enter the license plate number. | `field` |
| `fleet.plate_too_long` | 400 | Plate number must not exceed 32 characters. | License plate must be 32 characters or fewer. | `field` |
| `fleet.invalid_seats` | 400 | Seats count is invalid for the selected vehicle type. | Enter a valid seat count for this vehicle type. | `field` |
| `fleet.invalid_transmission` | 400 | A valid vehicle transmission is required. | Please select a transmission type. | `field` |
| `fleet.invalid_vehicle_type` | 400 | A valid vehicle type is required. | Please select Car or Motorbike. | `field` |
| `fleet.invalid_location` | 400 | Valid vehicle location is required. | Please pin a valid pickup location on the map. | `field` |
| `fleet.invalid_address` | 400 | Address is required. | Please enter the vehicle's pickup address. | `field` |
| `fleet.invalid_reference` | 400 | A valid reference ID is required. | Selected brand or model is invalid. Please re-select. | `field` |
| `fleet.invalid_name` | 400 | Brand or model name is required. *(shared code)* | Please enter a valid name. | `field` |
| `fleet.model_brand_mismatch` | 400 | Vehicle model does not belong to the selected brand. | The selected model doesn't match the chosen brand. | `field` |
| `fleet.model_vehicle_type_mismatch` | 400 | Vehicle model does not match the selected vehicle type. | The selected model doesn't match the chosen vehicle type. | `field` |
| `fleet.invalid_image` | 400 | Storage key cannot be empty. | The image failed to attach. Please re-upload it. | `toast` |
| `fleet.invalid_state` | 400 | *(shared across submit/approve/reject/unpublish/hide/show)* | **Prefer `detail`**, then reload vehicle status. | `reload` |
| `fleet.missing_primary_image` | 400 | A primary image is required. | Set a primary cover photo before submitting. | `field` |
| `fleet.insufficient_images` | 400 | At least 3 images are required for approval. | Upload at least 3 vehicle photos before submitting for approval. | `field` |
| `fleet.hidden_by_admin` | 400 | Vehicle was unpublished by admin and must be resubmitted and re-approved. | This listing was removed by an admin. Update it and resubmit for approval. | `reload` |
| `fleet.cannot_edit` | 400 | Vehicle details and images cannot be modified while pending approval or published. | Unpublish or wait for review to finish before editing this listing. | `reload` |
| `fleet.reason_required` | 400 | A reason is required. | Please enter a reason. | `field` |
| `fleet.only_draft_can_delete` | 400 | Only draft vehicles can be deleted. | Only draft listings can be deleted. Unpublish or hide it instead. | `toast` |
| `fleet.owner_not_eligible` | 403 | Only active owner accounts can create vehicles. | Complete owner onboarding to list a vehicle. | `redirect` → owner onboarding |
| `fleet.owner_required` | 403 | Only the vehicle owner can manage this vehicle. | You don't have permission to manage this vehicle. | `toast` |
| `fleet.not_found` | 404 | Vehicle not found. | This vehicle could not be found. | `redirect` |
| `fleet.image_not_found` | 404 | Image not found. | This photo no longer exists. Refreshing gallery. | `reload` |
| `fleet.owner_not_found` | 404 | Owner user was not found. | The owner account could not be found. | `toast` |
| `fleet.brand_not_found` | 404 | Vehicle brand was not found. | The selected brand no longer exists. | `reload` |
| `fleet.model_not_found` | 404 | Vehicle model was not found. | The selected model no longer exists. | `reload` |
| `fleet.plate_duplicate` | 409 | Plate number is already registered. | A vehicle with this license plate is already registered. | `field` |
| `fleet.brand_duplicate` | 409 | Brand name already exists. | This brand name already exists. | `field` |
| `fleet.brand_in_use` | 409 | *(shared: models or vehicles reference it)* | **Prefer `detail`** — remove linked models/vehicles before deleting this brand. | `toast` |
| `fleet.model_duplicate` | 409 | Model name already exists for this brand. | This model already exists under the selected brand. | `field` |
| `fleet.model_in_use` | 409 | *(shared: deleting model or changing its type while vehicles exist)* | **Prefer `detail`** — reassign or remove vehicles using this model first. | `toast` |
| `fleet.vehicle_has_bookings` | 409 | Cannot delete a vehicle that has existing bookings. | This vehicle has booking history and cannot be deleted. Hide it instead. | `toast` |
| `fleet.concurrency_conflict` | 409 | The vehicle was modified concurrently. Please reload and try again. | This vehicle was updated elsewhere. Reload and try again. | `reload` |

### 4.5 Handover

Sources:
- `be/src/Modules/Handover/CarRental.Modules.Handover/Errors/HandoverErrors.cs`
- `be/src/Modules/Handover/CarRental.Modules.Handover/Endpoints/HandoverEndpoints.cs`

| `errorCode` | HTTP | Backend `detail` | Suggested FE Message | UX Action |
|---|---|---|---|---|
| `handover.invalid_context` | 400 | Handover context is required. | Booking information is missing. Please reopen from the trip page. | `redirect` |
| `handover.inactive_context` | 400 | Booking is not active for handover. | This booking is no longer active for handover. | `reload` |
| `handover.invalid_photo` | 400 | Photo storage key cannot be empty. | Please select a valid photo to upload. | `field` |
| `handover.missing_hash` | 400 | Tamper-verification file hash is mandatory. | Photo verification failed. Please retry uploading the photo. | `retry` |
| `handover.invalid_odometer` | 400 | Odometer reading cannot be negative. | Enter a whole odometer reading of 0 or greater. | `field` |
| `handover.invalid_fuel` | 400 | Fuel level must be between 0 and 100 percent. | Fuel level must be between 0% and 100%. | `field` |
| `handover.missing_condition` | 400 | Vehicle condition must be recorded before confirmation. | Record the odometer reading and fuel level before confirming. | `field` |
| `handover.odometer_decreased` | 400 | Return odometer cannot be less than pickup odometer. | **Prefer `detail`** (includes both exact readings). | `field` |
| `handover.missing_mandatory_photo` | 400 | Missing mandatory photo for corner: `{corner}`. | **Prefer `detail`** — upload all 5 required inspection photos before confirming. | `field` |
| `handover.invalid_type` | 400 | Type must be either 'Pickup' or 'Return'. | Invalid handover type. Please reload this page. | `toast` |
| `handover.invalid_corner` | 400 | Corner must be one of: FrontLeft, FrontRight, RearLeft, RearRight, Dash. | Invalid photo angle. Please try uploading again. | `toast` |
| `handover.invalid_role` | 400 | ConfirmedByRole must be either 'Customer' or 'Owner'. | Unable to determine your role for confirmation. Please refresh. | `toast` |
| `handover.damage_note_too_long` | 400 | Damage note must not exceed 1000 characters. | Damage note must be 1,000 characters or fewer. | `field` |
| `handover.signature_token_too_long` | 400 | Signature token must not exceed 256 characters. | Signature data is invalid. Please try confirming again. | `toast` |
| `handover.not_participant` | 403 | Only the booking customer or vehicle owner can access this handover. | You don't have permission to access this inspection. | `redirect` |
| `handover.role_mismatch` | 403 | Authenticated user does not match the specified confirmation role. | Your account role doesn't match this confirmation step. Refresh and retry. | `reload` |
| `handover.not_found` | 404 | Handover record was not found. | Inspection record not found. Start a new inspection if eligible. | `reload` |
| `handover.already_exists` | 409 | A handover of this type already exists for the booking. | An inspection has already been started. Loading the existing record. | `reload` |
| `handover.booking_not_ready_for_pickup` | 409 | Booking must be in 'Paid' status before creating a pickup handover. | Complete payment before starting the pickup inspection. | `reload` |
| `handover.booking_not_in_progress` | 409 | Booking must be in 'InProgress' status before creating a return handover. | Return inspection is only available while the trip is in progress. | `reload` |
| `handover.pickup_too_early` | 409 | Pickup handover cannot be started more than 2 hours before the scheduled start time. | Pickup inspection opens 2 hours before the scheduled start time. | `toast` |
| `handover.booking_window_expired` | 409 | Cannot start pickup handover after the booking end time has passed. | The rental period has already ended, so pickup inspection can no longer start. | `reload` |
| `handover.immutable` | 409 | Confirmed handovers are immutable. | This inspection is already finalized and can no longer be edited. | `reload` |
| `handover.already_confirmed` | 409 | Handover has already been confirmed and is immutable. | You or both parties have already confirmed this inspection. Refreshing status. | `reload` |
| `handover.concurrent_photo_upload` | 409 | A photo for this corner was uploaded concurrently. Please retry. | Another upload for this angle just finished. Please refresh or retry. | `retry` |
| `handover.concurrent_confirmation` | 409 | Another confirmation was submitted concurrently. Please refresh and retry. | The other party just updated this inspection. Refresh and try again. | `reload` |

### 4.6 Notifications

Sources:
- `be/src/Modules/Notifications/CarRental.Modules.Notifications/Errors/NotificationsErrors.cs`
- `be/src/Modules/Notifications/CarRental.Modules.Notifications/Endpoints/NotificationsEndpoints.cs`

| `errorCode` | HTTP | Backend `detail` | Suggested FE Message | UX Action |
|---|---|---|---|---|
| `notifications.invalid_paging` | 400 | Page must be >= 1 and pageSize must be between 1 and 100. | Invalid pagination settings. Resetting to page 1. | `toast` |
| `notification.invalid_user` | 400 | User ID is required. | User information is missing. Please sign in again. | `toast` |
| `notification.invalid_content` | 400 | Notification content cannot be empty. | Notification message cannot be empty. | `field` |
| `notification.invalid_subject` | 400 | Notification subject must not exceed 256 characters. | Subject must be 256 characters or fewer. | `field` |
| `notification.invalid_dedup_key` | 400 | Deduplication key is required. | Could not process notification request. Please try again. | `toast` |
| `notification.invalid_state` | 409 | A completed notification cannot change state. | This notification has already been sent and can't be modified. | `reload` |

### 4.7 Payments & Deposits

Sources:
- `be/src/Modules/Payments/CarRental.Modules.Payments/Errors/PaymentsErrors.cs`
- `be/src/Modules/Payments/CarRental.Modules.Payments/Endpoints/PaymentEndpoints.cs`

| `errorCode` | HTTP | Backend `detail` | Suggested FE Message | UX Action |
|---|---|---|---|---|
| `deposit.invalid_booking` | 400 | Booking ID is required. | Missing booking reference. Please reopen from the trip page. | `toast` |
| `deposit.invalid_amount` | 400 | Deposit amount must be greater than zero. | Deposit amount must be greater than 0. | `field` |
| `deposit.invalid_deduction` | 400 | Deduction amount must be greater than zero. | Deduction amount must be greater than 0. | `field` |
| `deposit.invalid_deduct_amount` | 400 | Deduction amount must be greater than zero. | Deduction amount must be greater than 0. | `field` |
| `deposit.deduction_exceeds_amount` | 400 | Deduction amount cannot exceed total deposit amount. | Deduction cannot exceed the held deposit amount. | `field` |
| `deposit.invalid_percent` | 400 | Customer refund percentage must be between 0 and 100. | Refund percentage must be between 0% and 100%. | `field` |
| `deposit.not_found` | 404 | Security deposit was not found. | No security deposit record was found for this booking. | `toast` |
| `deposit.frozen` | 409 | Cannot release a frozen deposit. | This deposit is frozen pending dispute resolution. | `reload` |
| `deposit.invalid_state` | 409 | Deposit must be in `{expected}` state. Current status: `{current}`. | **Prefer `detail`**, then reload deposit status. | `reload` |
| `deposit.release_window_not_elapsed` | 409 | Deposit auto-release window has not elapsed yet. | This deposit isn't eligible for auto-release yet. | `reload` |
| `payment.invalid_booking` | 400 | Booking ID is required. | Missing booking reference. Please reopen from the booking page. | `toast` |
| `payment.invalid_amount` | 400 | Payment amount must be greater than zero. | Payment amount must be greater than 0. | `field` |
| `payment.invalid_deposit_portion` | 400 | Deposit portion cannot be negative. | Deposit portion cannot be negative. | `field` |
| `payment.deposit_exceeds_amount` | 400 | Deposit portion cannot exceed total payment amount. | Deposit portion cannot exceed the total payment. | `field` |
| `payment.invalid_transaction_id` | 400 | Gateway transaction ID is required. | Transaction reference is missing. Please retry. | `toast` |
| `payment.invalid_method` | 400 | Payment method must be VNPay, Paypal, Stripe, or Transfer. | Select a supported payment method (VNPay, PayPal, Stripe, or Bank Transfer). | `field` |
| `payment.invalid_refund_amount` | 400 | Refund amount must be greater than zero. | Refund amount must be greater than 0. | `field` |
| `payment.refund_reason_required` | 400 | A reason is required to refund a payment. | Please enter a refund reason. | `field` |
| `payment.refund_reason_too_long` | 400 | Refund reason must not exceed 500 characters. | Refund reason must be 500 characters or fewer. | `field` |
| `payment.invalid_return_url` | 400 | A valid HTTP/HTTPS return URL is required. | Payment redirect configuration is invalid. Please contact support. | `toast` |
| `payment.invalid_order_id` | 400 | Webhook order ID is invalid. | Invalid payment order reference. | `toast` |
| `payment.amount_mismatch` | 400 | Webhook payment amount does not match the pending payment amount. | Payment amount did not match the booking total. Contact support. | `toast` |
| `payment.webhook_payload_invalid` | 400 | *(varies by provider)* | Payment confirmation could not be verified. Contact support if charged. | `toast` |
| `payment.invalid_paypal_order_id` | 400 | PayPal order ID is required. | PayPal session is missing. Please start checkout again. | `retry` |
| `payment.stripe_deadline_too_short` | 400 | Stripe checkout requires at least 30 minutes remaining before the payment deadline. | Less than 30 minutes remain before payment expires—choose another payment method (e.g., VNPay, PayPal, or Bank Transfer). | `field` |
| `payment.invalid_signature` | 401 | Invalid payment gateway webhook signature. | Payment verification signature was invalid. | `toast` |
| `payment.not_participant` | 403 | You are not authorized to access this payment. | You don't have permission to view this payment. | `redirect` |
| `payment.not_owner` | 403 | Only the vehicle owner or an admin can manage this deposit. | Only the vehicle owner or an admin can manage this deposit. | `toast` |
| `payment.unified_webhook_disabled` | 403 | Unified webhook endpoint is disabled when real payment gateways are enabled. | This webhook endpoint is disabled in this environment. | `toast` |
| `payment.not_found` | 404 | Payment transaction was not found. | Payment record could not be found. | `redirect` |
| `payment.invalid_state` | 409 | Payment must be in `{expected}` state. Current status: `{current}`. | **Prefer `detail`**, then reload payment status. | `reload` |
| `payment.refund_exceeds_amount` | 409 | Refund amount exceeds the remaining refundable payment amount. | Refund amount exceeds what is still refundable. | `field` |
| `payment.missing_gateway_transaction_id` | 409 | Payment does not have a gateway transaction ID to refund. | This payment cannot be refunded online because no gateway transaction ID was recorded. | `toast` |
| `payment.booking_not_payable` | 409 | Booking must be in Confirmed status before payment can be initiated. | This booking isn't ready for payment yet (or has already been paid/expired). | `reload` |
| `payment.window_closing_soon` | 409 | Payment window is closing soon; new checkout sessions cannot be started. | The payment deadline is too close to start a new checkout. Refresh to check booking status. | `reload` |
| `payment.concurrent_operation` | 409 | Another payment operation is currently in progress. Please retry. | A payment request is already processing. Wait a moment and refresh. | `retry` |
| `payment.gateway_not_configured` | 500 | Payment gateway `'{provider}'` is not configured. | This payment method is temporarily unavailable. Please choose another method. | `toast` |
| `payment.gateway_failure` | 502 | Payment gateway rejected the checkout request. | The payment provider couldn't start checkout. Please try again or pick another method. | `retry` |
| `payment.gateway_request_failed` | 502 | Payment gateway request failed. | Could not reach the payment provider. Please try again shortly. | `retry` |
| `payment.paypal_capture_failed` | 502 | PayPal order capture failed. | We couldn't complete your PayPal payment. Check your PayPal activity before retrying. | `retry` |

### 4.8 Pricing

Sources:
- `be/src/Modules/Pricing/CarRental.Modules.Pricing/Errors/PricingErrors.cs`
- `be/src/Modules/Pricing/CarRental.Modules.Pricing/Entities/CancellationPolicy.cs`
- `be/src/Modules/Pricing/CarRental.Modules.Pricing/Validators/PricingRequestValidators.cs`

| `errorCode` | HTTP | Backend `detail` | Suggested FE Message | UX Action |
|---|---|---|---|---|
| `pricing.invalid_vehicle` | 400 | Vehicle ID is required. | Please select a vehicle. | `toast` |
| `pricing.invalid_weekday_rate` | 400 | Weekday rate must be greater than zero. | Weekday rate must be greater than 0. | `field` |
| `pricing.invalid_weekend_rate` | 400 | Weekend rate must be greater than zero. | Weekend rate must be greater than 0. | `field` |
| `pricing.invalid_hourly_rate` | 400 | Hourly rate must be greater than zero. | Hourly rate must be greater than 0. | `field` |
| `pricing.invalid_deposit` | 400 | Deposit amount cannot be negative. | Deposit amount cannot be negative. | `field` |
| `pricing.invalid_km_limit` | 400 | Daily KM limit must be greater than zero. | Daily distance limit must be greater than 0 km. | `field` |
| `pricing.invalid_fee_amount` | 400 | Fee amount cannot be negative. | Fee amount cannot be negative. | `field` |
| `pricing.invalid_period` | 400 | Rental period is required. | Please select pickup and return dates. | `field` |
| `pricing.period_too_long` | 400 | Rental period cannot exceed 365 days. | Maximum rental duration is 365 days. | `field` |
| `pricing.amount_overflow` | 400 | Calculated quote amount exceeds the supported maximum. | The calculated total is too large. Shorten the rental period or contact support. | `field` |
| `pricing.currency_mismatch` | 400 | All rates, deposit, and fee rules must use the same currency. | Make sure all rates, deposit, and fees use the same currency. | `field` |
| `policy.empty_tiers` | 400 | Cancellation policy must have at least one tier. | Add at least one cancellation policy tier. | `field` |
| `policy.non_monotonic_refund` | 400 | Refund percentage must not increase as cancellation approaches pickup time. | Refund % must decrease (or stay the same) as pickup gets closer. | `field` |
| `tier.invalid_hours` | 400 | Hours before start cannot be negative. | Hours before pickup cannot be negative. | `field` |
| `tier.invalid_percent` | 400 | Refund percent must be between 0 and 100. | Refund percentage must be between 0% and 100%. | `field` |
| `pricing.owner_required` | 403 | Only the vehicle owner can configure pricing. | You don't have permission to edit pricing for this vehicle. | `toast` |
| `pricing.not_found` | 404 | Pricing plan was not found for the vehicle. | Pricing hasn't been configured for this vehicle yet. | `toast` |
| `pricing.concurrent_modification` | 409 | Pricing plan is being updated by another request. Please retry. | Pricing was just updated elsewhere. Refresh and try again. | `retry` |

> Note: `PricingRequestValidators` also emits `datetime_range.invalid_range` (documented in [Section 3.2](#32-shared-value-objects-carrentalbuildingblocksdomain)).

### 4.9 Reporting

Source: `be/src/Modules/Reporting/CarRental.Modules.Reporting/Errors/ReportingErrors.cs`

| `errorCode` | HTTP | Backend `detail` | Suggested FE Message | UX Action |
|---|---|---|---|---|
| `reporting.invalid_date_range` | 400 | End date must be on or after start date. | End date must be on or after start date. | `field` |
| `reporting.range_too_large` | 400 | Date range cannot exceed 366 days. | Choose a date range of 366 days or less. | `field` |
| `reporting.invalid_owner` | 400 | Owner ID is required. | Please select a valid owner. | `field` |
| `reporting.invalid_period` | 400 | Month must be 1-12 and year must be valid. | Choose a valid month (1–12) and year. | `field` |
| `reporting.forbidden_owner_access` | 403 | Owners can only view their own revenue report. | You can only view revenue reports for your own account. | `toast` |

### 4.10 Reviews

Sources:
- `be/src/Modules/Reviews/CarRental.Modules.Reviews/Errors/ReviewsErrors.cs`
- `be/src/Modules/Reviews/CarRental.Modules.Reviews/Endpoints/ReviewsEndpoints.cs`

| `errorCode` | HTTP | Backend `detail` | Suggested FE Message | UX Action |
|---|---|---|---|---|
| `review.invalid_booking` | 400 | Reviewable booking context is required. | You can only review a completed booking. | `toast` |
| `review.invalid_paging` | 400 | Page must be >= 1 and page size 1–100. | Invalid pagination settings. Resetting to page 1. | `toast` |
| `review.invalid_rating` | 400 | Rating must be between 1 and 5 stars. | Select a rating from 1 to 5 stars. | `field` |
| `review.empty_content` | 400 | Review content cannot be empty. | Please write a short review before submitting. | `field` |
| `review.content_too_long` | 400 | Review content must not exceed 2000 characters. | Review must be 2,000 characters or fewer. | `field` |
| `review.invalid_admin` | 400 | Admin ID is required for moderation. | Admin permissions are required to moderate reviews. | `toast` |
| `review.missing_reason` | 400 | A moderation reason is required to hide a review. | Enter a reason for hiding this review. | `field` |
| `review.reason_too_long` | 400 | Moderation reason must not exceed 500 characters. | Moderation reason must be 500 characters or fewer. | `field` |
| `review.conflicting_moderation_reasons` | 400 | Use the same moderation reason in the request body and query string. | Conflicting moderation reasons submitted. Please retry. | `toast` |
| `review.forbidden` | 403 | Only the renter who completed the trip can review this vehicle. | Only the renter of a completed trip can leave a review. | `toast` |
| `review.not_found` | 404 | Review was not found. | This review no longer exists. | `reload` |
| `review.already_reviewed` | 409 | This booking has already been reviewed. | You've already submitted a review for this trip. | `reload` |
| `review.invalid_state` | 409 | Review is not in a state that allows this moderation action. | This review can't be moderated in its current state. Refreshing list. | `reload` |
| `review.concurrency_conflict` | 409 | The review or rating summary was modified concurrently. Please retry. | This review was updated elsewhere. Refresh and try again. | `retry` |

### 4.11 Search

Source: `be/src/Modules/Search/CarRental.Modules.Search/Errors/SearchErrors.cs`

| `errorCode` | HTTP | Backend `detail` | Suggested FE Message | UX Action |
|---|---|---|---|---|
| `search.invalid_paging` | 400 | Page >= 1 and page size 1–100. | Invalid pagination settings. Resetting to page 1. | `toast` |
| `search.invalid_price_range` | 400 | Price range is invalid. | Minimum price cannot be greater than maximum price (or negative). | `field` |
| `search.invalid_location` | 400 | Latitude and longitude must both be provided, and radiusKm must be greater than zero when specified. | Provide both latitude and longitude, and use a search radius greater than 0 km if specified. | `field` |
| `search.invalid_vehicle_type` | 400 | Vehicle type must be 'Car' or 'Motorbike'. | Choose either Car or Motorbike. | `field` |
| `search.invalid_transmission` | 400 | Transmission must be 'Auto' or 'Manual'. | Choose either Auto or Manual transmission. | `field` |
| `search.invalid_date_range` | 400 | Both startTime and endTime are required and startTime must be earlier than endTime. | Select both pickup and return dates, with return after pickup. | `field` |

### 4.12 Support

Sources:
- `be/src/Modules/Support/CarRental.Modules.Support/Errors/SupportErrors.cs`
- `be/src/Modules/Support/CarRental.Modules.Support/Entities/SupportTicket.cs`

| `errorCode` | HTTP | Backend `detail` | Suggested FE Message | UX Action |
|---|---|---|---|---|
| `support.invalid_booking` | 400 | Booking ID is required. | Please select the booking related to this ticket. | `field` |
| `support.invalid_paging` | 400 | Page >= 1 and page size 1–100. | Invalid pagination settings. Resetting to page 1. | `toast` |
| `support.invalid_reporter` | 400 | Reporter ID is required. | Please sign in again to submit a ticket. | `toast` |
| `support.empty_message` | 400 | Message content cannot be empty. | Please enter a message. | `field` |
| `support.message_too_long` | 400 | Message content must not exceed 4000 characters. | Message must be 4,000 characters or fewer. | `field` |
| `support.invalid_sender` | 400 | Sender ID is required. | Please sign in again to send a message. | `toast` |
| `support.invalid_admin` | 400 | Admin ID is required. | Admin permissions are required for this action. | `toast` |
| `support.invalid_percent` | 400 | Customer deposit refund percentage must be between 0 and 100. | Deposit refund percentage must be between 0% and 100%. | `field` |
| `support.missing_resolution_note` | 400 | Resolution ruling note is required. | Enter a ruling note before resolving this ticket. | `field` |
| `support.resolution_note_too_long` | 400 | Resolution ruling note must not exceed 2000 characters. | Resolution note must be 2,000 characters or fewer. | `field` |
| `support.attachment_key_too_long` | 400 | Attachment key must not exceed 500 characters. | Attachment reference is too long. Please re-upload the file. | `toast` |
| `support.invalid_attachment_key` | 400 | Attachment key must belong to an evidence upload created by this user. | You can only attach evidence files uploaded by your own account. | `field` |
| `support.forbidden` | 403 | You are not allowed to access this support ticket. | You don't have permission to view this support ticket. | `redirect` |
| `support.not_booking_participant` | 403 | Only booking participants can open a support ticket. | Only the renter or vehicle owner can open a ticket for this booking. | `toast` |
| `support.not_found` | 404 | Support ticket was not found. | This support ticket could not be found. | `redirect` |
| `support.invalid_state` | 409 | Only open tickets can be moved to in-progress. Current status: `{Status}`. | Only open tickets can be moved to In Progress. Refreshing ticket. | `reload` |
| `support.ticket_resolved` | 409 | Cannot add messages to a resolved ticket. | This ticket is already resolved and no longer accepts new messages. | `reload` |
| `support.already_resolved` | 409 | Ticket has already been resolved. | This ticket has already been resolved. | `reload` |
| `support.concurrency_conflict` | 409 | The support ticket was modified concurrently. Please reload and try again. | This ticket was just updated elsewhere. Refresh and try again. | `reload` |

### 4.13 Users & Auth

Sources:
- `be/src/Modules/Users/CarRental.Modules.Users/Errors/UsersErrors.cs`
- `be/src/Modules/Users/CarRental.Modules.Users/Services/UsersApiService.cs`
- `be/src/Modules/Users/CarRental.Modules.Users/UsersModule.cs`

| `errorCode` | HTTP | Backend `detail` / Note | Suggested FE Message | UX Action |
|---|---|---|---|---|
| `users.invalid_paging` | 400 | Page >= 1 and page size 1–100. | Invalid pagination settings. Resetting to page 1. | `toast` |
| `users.invalid_email` | 400 | Email cannot be empty. | Please enter a valid email address. | `field` |
| `users.invalid_phone` | 400 | Phone number cannot be empty. | Please enter a valid phone number. | `field` |
| `users.invalid_password` | 400 | Password must be at least 8 characters and contain uppercase, lowercase, and digit characters. | Use at least 8 characters with uppercase, lowercase, and a number. | `field` |
| `users.invalid_fullname` | 400 | Full name cannot be empty. | Please enter your full name. | `field` |
| `users.cannot_ban_self` | 400 | Administrators cannot ban their own account. | You cannot ban your own account. | `toast` |
| `users.invalid_document` | 400 | Storage key cannot be empty. | Please upload your document image first. | `field` |
| `users.document_missing` | 400 | Document image must be uploaded before submitting verification. | Upload the required document image before submitting. | `field` |
| `users.invalid_document_number` | 400 | National ID (CCCD) number must contain 9 to 12 digits. | CCCD number must be 9 to 12 digits. | `field` |
| `users.invalid_license_number` | 400 | Driver's license (GPLX) number must contain 12 digits. | Driver's license (GPLX) number must be exactly 12 digits. | `field` |
| `users.invalid_license_class` | 400 | A valid driver's license class is required. | Select a valid driver's license class. | `field` |
| `users.reject_reason_required` | 400 | A reason must be provided when rejecting a document. | Enter a rejection reason before continuing. | `field` |
| `users.invalid_tax_code` | 400 | *(shared: tax code required or exceeds 64 chars)* | **Prefer `detail`** — enter a valid tax code (up to 64 characters). | `field` |
| `users.invalid_role_for_owner_onboarding` | 409 | Only Customer accounts can apply to become an owner. | Only customer accounts can apply to become a vehicle owner. | `toast` |
| `users.already_owner` | 409 | User already has the Owner role. | Your account already has vehicle owner access. | `reload` |
| `users.owner_onboarding_pending` | 409 | An owner onboarding request is already pending. | Your owner onboarding request is already pending review. | `reload` |
| `users.invalid_owner_documents` | 400 | Business document keys must not be empty. | Please upload valid business documents before submitting. | `field` |
| `users.owner_documents_limit_exceeded` | 400 | At most five business documents may be submitted. | You can submit up to 5 business documents. | `field` |
| `users.owner_onboarding_not_found` | 404 | Owner onboarding profile not found. | Owner onboarding profile could not be found. | `reload` |
| `users.owner_reject_reason_required` | 400 | A reason must be provided when rejecting an owner onboarding request. | Enter a rejection reason for this owner onboarding request. | `field` |
| `users.invalid_owner_reject_reason` | 400 | The rejection reason must not exceed 500 characters. | Rejection reason must be 500 characters or fewer. | `field` |
| `users.no_pending_owner_request` | 400 | No pending owner onboarding request found. | There is no pending owner application to review. | `reload` |
| `users.action_token_required` | 400 | Verification or reset token is required. | The link is incomplete. Request a new email link. | `redirect` |
| `users.invalid_action_token` | 400 | The verification or reset token is invalid or has expired. | This link is invalid or has expired. Request a new one. | `redirect` |
| `users.unsupported_oauth_provider` | 400 | The specified OAuth provider is not supported. | This sign-in provider isn't supported. | `toast` |
| `users.invalid_credentials` | 401 | *(shared: missing identifier/password or wrong password)* | Invalid email/phone or password. | `field` |
| `users.invalid_oauth_token` | 401 | The external OAuth token could not be validated. | Could not verify your sign-in with the provider. Please try again. | `retry` |
| `users.invalid_refresh_token` | 400 / 401 / 409 | *(shared: required, invalid/expired, or no longer active)* | Your session has expired. Please sign in again. | `redirect` → login |
| `users.verification_required` | 403 | User must verify both citizen ID (CCCD) and driver's license (GPLX) before accessing this resource. | Verify both your CCCD and driver's license (GPLX) to continue. | `redirect` → profile verification |
| `users.forbidden` | 403 | You are not allowed to perform this action. | You don't have permission to perform this action. | `toast` |
| `users.not_found` | 404 | User not found. | Account could not be found. | `toast` |
| `users.document_not_found` | 404 | Identity document not found. | This verification document could not be found. | `reload` |
| `users.external_login_not_found` | 404 | The specified external login is not linked to this account. | This login provider isn't linked to your account. | `reload` |
| `users.duplicate` | 409 | Email or phone already in use. | An account with this email or phone number already exists. | `field` |
| `users.cannot_ban_admin` | 409 | Cannot ban an administrator account. | Administrator accounts cannot be banned. | `toast` |
| `users.banned` | 409 | *(shared: profile, docs, owner onboarding/approval, banned account)* | **Prefer `detail`**, or "This account is unavailable or suspended." | `toast` |
| `users.oauth_email_not_verified` | 409 | The external provider email address is not verified. | Verify your email address with the sign-in provider first. | `toast` |
| `users.oauth_link_conflict` | 409 | An unverified account with this email already exists. | An unverified account already uses this email. Verify it first, then link this provider in account settings. | `redirect` → auth/settings |
| `users.external_login_already_linked` | 409 | This external login provider is already linked to an account. | This provider account is already linked. | `toast` |
| `users.cannot_unlink_last_login` | 409 | Cannot unlink the only login method without a password set. | Set a password before removing your last sign-in method. | `redirect` → security settings |

---

## 5. Recommended Implementation Pattern (Frontend)

Centralize mapping in `fe/src/shared/lib/error-messages.ts` and call it from `getErrorMessage()` in `fe/src/shared/lib/query-client.ts`:

```ts
import { isAxiosError } from 'axios'
import type { ApiError } from '@/types/api.types'

/**
 * Codes whose backend `detail` contains dynamic values (IDs, statuses, counts,
 * eligibility reasons) or is reused across multiple contexts. Prefer `detail`.
 */
const PREFER_DETAIL_CODES = new Set<string>([
  'booking.customer_not_eligible',
  'booking.invalid_state',
  'deposit.invalid_state',
  'payment.invalid_state',
  'handover.odometer_decreased',
  'handover.missing_mandatory_photo',
  'fleet.invalid_state',
  'fleet.brand_in_use',
  'fleet.model_in_use',
  'users.banned',
  'storage.file_too_large',
])

export const ERROR_CODE_MESSAGES: Record<string, string> = {
  // Add entries from Sections 3 & 4 here, starting with highest-traffic flows:
  'handover.pickup_too_early': 'Pickup inspection opens 2 hours before the scheduled start time.',
  'handover.booking_window_expired': 'The rental period has already ended, so pickup inspection can no longer start.',
  'handover.booking_not_ready_for_pickup': 'Complete payment before starting the pickup inspection.',
  'handover.already_exists': 'An inspection has already been started. Reloading the existing record.',
  'booking.pickup_too_early': 'Trip cannot be started more than 2 hours before the scheduled pickup time.',
  'booking.window_expired': 'The scheduled rental period has already ended, so this trip cannot be started.',
  'availability.slot_unavailable': 'These dates are no longer available. Please choose different dates.',
  'users.verification_required': 'Verify both your CCCD and driver\'s license (GPLX) to continue.',
  'payment.stripe_deadline_too_short': 'Less than 30 minutes remain before payment expires—choose another payment method.',
  'rate_limit.exceeded': 'Too many requests. Please wait a moment and try again.',
  'concurrency.conflict': 'This item was updated elsewhere. Refresh and try again.',
  'storage.invalid_file_signature':
    'The file content does not match its format or may be damaged. Choose a valid JPG, PNG, WEBP or PDF file; renaming HEIC to JPG does not convert it.',
}

export function getApiErrorCode(error: unknown): string | undefined {
  return isAxiosError<ApiError>(error) ? error.response?.data?.errorCode : undefined
}

export function resolveApiErrorMessage(error: unknown, fallback = 'An error occurred. Please try again.'): string {
  if (!isAxiosError<ApiError>(error)) return fallback
  const data = error.response?.data
  const code = data?.errorCode

  if (code && PREFER_DETAIL_CODES.has(code) && data?.detail) return data.detail
  if (code && ERROR_CODE_MESSAGES[code]) return ERROR_CODE_MESSAGES[code]
  return data?.detail ?? data?.message ?? data?.title ?? error.message ?? fallback
}
```

### Immediate FE Cleanup Targets

1. **`fe/src/features/bookings/pages/HandoverPage.tsx`** — `uploadPhoto` and `saveAndConfirm` catch blocks still swallow errors with static strings instead of calling `getErrorMessage(err)`. Also auto-call `load()` on `handover.already_exists` instead of showing an error.
2. **`fe/src/shared/lib/query-client.ts`** — migrate the inline `storage.invalid_file_signature` check into `ERROR_CODE_MESSAGES`.
3. **`fe/src/features/vehicles/components/BookingModal.tsx`** — keep the `booking.incompatible_driver_license` inline state flag, and also map `booking.customer_not_eligible`, `availability.slot_unavailable`, and `users.verification_required`.
4. **Global interceptor (`fe/src/shared/lib/axios.ts`)** — handle `429 rate_limit.exceeded` (surface `Retry-After`) and consider leaving `users.verification_required` (`403`) to trigger a verification banner/CTA instead of a generic error.
5. **High-value UX enhancement** — when multiple `errorCode`s share a code (`users.banned`, `users.invalid_refresh_token`, `fleet.invalid_state`, `fleet.brand_in_use`, `fleet.model_in_use`), prefer `problem.detail` as shown in `PREFER_DETAIL_CODES` above.
