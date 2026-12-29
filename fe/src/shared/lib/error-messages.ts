import { isAxiosError } from 'axios'
import type { ApiError } from '@/types/api.types'

/**
 * Error codes whose backend `detail` carries dynamic values (IDs, statuses,
 * counts, eligibility reasons) or is reused across multiple contexts.
 * Prefer `detail` when available, falling back to `ERROR_CODE_MESSAGES`.
 */
const PREFER_DETAIL_CODES = new Set<string>([
  'booking.customer_not_eligible',
  'booking.invalid_state',
  'booking.incompatible_driver_license',
  'deposit.invalid_state',
  'payment.invalid_state',
  'handover.odometer_decreased',
  'handover.missing_mandatory_photo',
  'fleet.invalid_state',
  'fleet.brand_in_use',
  'fleet.model_in_use',
  'users.banned',
  'users.invalid_tax_code',
  'storage.file_too_large',
])

/**
 * User-friendly messages keyed by backend RFC 9457 `errorCode`.
 * Source catalog: `be/docs/fe-error-code-mapping.md`.
 */
export const ERROR_CODE_MESSAGES: Record<string, string> = {
  // Global / middleware / validation
  'auth.unauthorized': 'Your session has expired. Please sign in again.',
  'rate_limit.exceeded': 'Too many requests. Please wait a moment and try again.',
  'concurrency.conflict': 'This item was updated elsewhere. Refresh and try again.',
  'domain.error': 'The request could not be completed because it violates a business rule.',
  'server.unhandled_error': 'Something went wrong on our side. Please try again later.',
  'request.unsupported_media_type': 'Invalid request format. Please try again or contact support.',
  'request.missing_body': 'Required information is missing. Please check the form and retry.',
  'request.bad_request': 'The request could not be processed. Please check your input.',
  'validation.invalid_json': 'The submitted data could not be read. Please refresh and try again.',
  'validation.null_request': 'Required information is missing. Please check the form and retry.',

  // Shared value objects
  'address.invalid_line': 'Please enter a street address.',
  'address.invalid_city': 'Please select or enter a city.',
  'datetime_range.invalid_range': 'Return date/time must be after pickup date/time.',
  'file_reference.invalid_storage_key': 'The uploaded file reference is missing. Please re-upload the file.',
  'file_reference.invalid_size': 'The selected file appears invalid. Please choose another file.',
  'file_reference.private_url_forbidden': 'Unable to attach this private file. Please re-upload it.',
  'geopoint.invalid_latitude': 'Selected map location is invalid. Please pick a point on the map again.',
  'geopoint.invalid_longitude': 'Selected map location is invalid. Please pick a point on the map again.',
  'money.negative_amount': 'Amount cannot be negative.',
  'money.invalid_currency': 'Please use a valid 3-letter currency code (e.g., VND, USD).',
  'money.negative_result': 'Discount or deduction cannot exceed the total amount.',
  'money.negative_multiplier': 'Value cannot be negative.',
  'money.negative_percentage': 'Percentage cannot be negative.',
  'money.currency_mismatch': 'All amounts must use the same currency.',
  'phone_number.empty': 'Please enter a phone number.',
  'phone_number.invalid_format': 'Enter a valid phone number (e.g., +84...).',
  'rating.out_of_range': 'Please select a rating between 1 and 5 stars.',

  // Storage
  'storage.invalid_file_signature':
    'The file content does not match its format or may be damaged. Choose a valid JPG, PNG, WEBP or PDF file; renaming HEIC to JPG does not convert it.',
  'storage.empty_stream': 'The selected file is empty. Please choose another file.',
  'storage.file_too_large': 'This file is too large. Please upload a smaller file.',
  'storage.unsupported_content_type': 'Unsupported file format. Choose a valid JPG, PNG, WEBP, or PDF file.',
  'storage.invalid_folder': 'Upload destination is invalid. Please refresh and try again.',
  'storage.invalid_storage_key': 'The file reference is invalid. Please re-upload the file.',
  'storage.private_transform_not_supported':
    'This private file cannot be resized. Open the original file link returned by the API.',
  'storage.upload_failed': 'Upload failed due to a storage issue. Please try again.',
  'storage.delete_failed': 'Could not remove the file right now. Please try again.',
  'storage.url_generation_failed': 'Could not load the file link. Please refresh and retry.',

  // Audit
  'audit.invalid_paging': 'Invalid pagination settings. Resetting to page 1.',
  'audit.invalid_date_range': 'Start date must be on or before end date.',
  'audit.invalid_entity': 'Both entity type and entity ID are required to filter.',
  'audit.empty_actor_id': 'Please provide a valid actor ID.',
  'audit.empty_event_id': 'Internal audit error. Please try again.',
  'audit.empty_timestamp': 'Internal audit error. Please try again.',
  'audit.empty_action': 'Internal audit error. Please try again.',
  'audit.empty_entity_name': 'Internal audit error. Please try again.',
  'audit.empty_entity_id': 'Internal audit error. Please try again.',
  'audit.action_too_long': 'Action value is too long (max 128 characters).',
  'audit.entity_name_too_long': 'Entity name is too long (max 128 characters).',
  'audit.entity_id_too_long': 'Entity ID is too long (max 128 characters).',
  'audit.append_only': 'Audit logs are read-only and cannot be edited or deleted.',

  // Availability
  'availability.invalid_vehicle': 'Please select a vehicle first.',
  'availability.invalid_booking': 'Missing booking reference. Please reload the page.',
  'availability.invalid_range': 'Please select both start and end date/time.',
  'availability.past_date': 'Choose a start time in the future.',
  'availability.range_too_large': 'You can view up to 180 days of calendar availability at a time.',
  'availability.invalid_block_type': 'Choose either "Owner Blocked" or "Maintenance" as the block reason.',
  'availability.invalid_entry_type': 'Booking entries cannot be removed manually from the calendar.',
  'availability.reason_too_long': 'Reason must be 500 characters or fewer.',
  'availability.not_calendar_owner': "You don't have permission to edit this vehicle's calendar.",
  'availability.hold_not_found_or_expired': 'Your reservation hold has expired. Please start a new booking.',
  'availability.entry_not_found': 'This calendar block no longer exists. Refreshing your calendar.',
  'availability.slot_unavailable': 'These dates are no longer available. Please choose different dates.',
  'availability.concurrent_operation': 'The calendar is updating right now. Please try again in a moment.',

  // Bookings
  'booking.invalid_customer': 'Please sign in again to place a booking.',
  'booking.invalid_owner': 'Vehicle owner information is missing. Please refresh and retry.',
  'booking.invalid_vehicle': 'Please select a valid vehicle.',
  'booking.customer_is_owner': 'You cannot book your own vehicle.',
  'booking.invalid_period': 'Please select both pickup and return times.',
  'booking.start_in_past': 'Pickup time must be in the future.',
  'booking.start_too_soon': 'Pickup time must be at least 15 hours from now.',
  'booking.invalid_duration': 'Return time must be after pickup time.',
  'booking.duration_too_short': 'Rental duration must be at least 4 hours.',
  'booking.too_far_in_advance': 'You can book up to 30 days in advance.',
  'booking.invalid_location': 'Please enter a pickup location.',
  'booking.missing_line_items': 'Price breakdown could not be generated. Please retry.',
  'booking.missing_rent_item': 'Rental price information is missing. Please refresh the quote.',
  'booking.missing_deposit_item': 'Security deposit information is missing. Please refresh the quote.',
  'booking.missing_policy': 'Cancellation policy is missing. Please refresh and retry.',
  'booking.invalid_admin': 'Admin credentials are required for this action.',
  'booking.invalid_fee': 'Over-km fee amount must be greater than 0.',
  'booking.reason_required': 'Please enter a reason to continue.',
  'booking.invalid_status_filter': 'Invalid status filter selected. Resetting filter.',
  'booking.invalid_penalty_party': 'Select Customer, Owner, or None for the penalty party.',
  'booking.invalid_rental_purpose': 'Choose a valid rental purpose.',
  'booking.purpose_note_required': 'Please describe your rental purpose when choosing "Other".',
  'booking.purpose_note_too_long': 'Purpose note must be 500 characters or fewer.',
  'booking.customer_not_eligible': 'Your account is not eligible to create a booking right now.',
  'booking.incompatible_driver_license':
    "A verified driver's license compatible with this vehicle is required to book it.",
  'booking.not_owner': 'Only the vehicle owner can perform this action.',
  'booking.not_customer': 'Only the renter can cancel this booking.',
  'booking.not_participant': "You don't have permission to view this booking.",
  'booking.not_found': 'This booking could not be found.',
  'booking.trip_in_progress': 'You cannot cancel a trip that has already started. Contact support for help.',
  'booking.over_km_requires_completed': 'Over-km fees can only be added after the trip is completed.',
  'booking.vehicle_not_published': 'This vehicle is currently unavailable for booking.',
  'booking.not_yet_expired': 'This booking has not reached its expiration deadline yet.',
  'booking.already_started': "This booking's start time has already passed, so it can no longer be approved.",
  'booking.hold_expired': 'The reservation hold has expired, so this booking can no longer be approved.',
  'booking.pickup_too_early': 'Trip cannot be started more than 2 hours before the scheduled pickup time.',
  'booking.window_expired': 'The scheduled rental period has already ended, so this trip cannot be started.',
  'booking.invalid_state': 'This booking cannot be updated in its current status. Refresh to check the latest state.',
  'booking.terminal_state': 'This booking is already finalized and can no longer be modified.',
  'booking.concurrent_modification': 'This booking was just updated elsewhere. Refresh and try again.',

  // Fleet
  'fleet.invalid_paging': 'Invalid pagination settings. Resetting to page 1.',
  'fleet.invalid_sort': 'Sort by must be plate, vehicle, or address.',
  'fleet.invalid_sort_direction': 'Sort direction must be ascending or descending.',
  'fleet.invalid_owner': 'Owner account information is missing. Please sign in again.',
  'fleet.invalid_plate': 'Please enter the license plate number.',
  'fleet.plate_too_long': 'License plate must be 32 characters or fewer.',
  'fleet.invalid_seats': 'Enter a valid seat count for this vehicle type.',
  'fleet.invalid_transmission': 'Please select a transmission type.',
  'fleet.invalid_vehicle_type': 'Please select Car or Motorbike.',
  'fleet.invalid_location': 'Please pin a valid pickup location on the map.',
  'fleet.invalid_address': "Please enter the vehicle's pickup address.",
  'fleet.invalid_reference': 'Selected brand or model is invalid. Please re-select.',
  'fleet.invalid_name': 'Please enter a valid name.',
  'fleet.model_brand_mismatch': "The selected model doesn't match the chosen brand.",
  'fleet.model_vehicle_type_mismatch': "The selected model doesn't match the chosen vehicle type.",
  'fleet.invalid_image': 'The image failed to attach. Please re-upload it.',
  'fleet.invalid_state': 'This vehicle cannot perform this action in its current status.',
  'fleet.missing_primary_image': 'Set a primary cover photo before submitting.',
  'fleet.insufficient_images': 'Upload at least 3 vehicle photos before submitting for approval.',
  'fleet.hidden_by_admin': 'This listing was removed by an admin. Update it and resubmit for approval.',
  'fleet.cannot_edit': 'Unpublish or wait for review to finish before editing this listing.',
  'fleet.reason_required': 'Please enter a reason.',
  'fleet.only_draft_can_delete': 'Only draft listings can be deleted. Unpublish or hide it instead.',
  'fleet.owner_not_eligible': 'Complete owner onboarding to list a vehicle.',
  'fleet.owner_required': "You don't have permission to manage this vehicle.",
  'fleet.not_found': 'This vehicle could not be found.',
  'fleet.image_not_found': 'This photo no longer exists. Refreshing gallery.',
  'fleet.owner_not_found': 'The owner account could not be found.',
  'fleet.brand_not_found': 'The selected brand no longer exists.',
  'fleet.model_not_found': 'The selected model no longer exists.',
  'fleet.plate_duplicate': 'A vehicle with this license plate is already registered.',
  'fleet.brand_duplicate': 'This brand name already exists.',
  'fleet.brand_in_use': 'Remove linked models or vehicles before deleting this brand.',
  'fleet.model_duplicate': 'This model already exists under the selected brand.',
  'fleet.model_in_use': 'Reassign or remove vehicles using this model first.',
  'fleet.vehicle_has_bookings': 'This vehicle has booking history and cannot be deleted. Hide it instead.',
  'fleet.concurrency_conflict': 'This vehicle was updated elsewhere. Reload and try again.',

  // Handover
  'handover.invalid_context': 'Booking information is missing. Please reopen from the trip page.',
  'handover.inactive_context': 'This booking is no longer active for handover.',
  'handover.invalid_photo': 'Please select a valid photo to upload.',
  'handover.missing_hash': 'Photo verification failed. Please retry uploading the photo.',
  'handover.invalid_odometer': 'Enter a whole odometer reading of 0 or greater.',
  'handover.invalid_fuel': 'Fuel level must be between 0% and 100%.',
  'handover.missing_condition': 'Record the odometer reading and fuel level before confirming.',
  'handover.odometer_decreased': 'Return odometer reading cannot be less than the pickup reading.',
  'handover.missing_mandatory_photo': 'Upload all 5 required inspection photos before confirming.',
  'handover.invalid_type': 'Invalid handover type. Please reload this page.',
  'handover.invalid_corner': 'Invalid photo angle. Please try uploading again.',
  'handover.invalid_role': 'Unable to determine your role for confirmation. Please refresh.',
  'handover.damage_note_too_long': 'Damage note must be 1,000 characters or fewer.',
  'handover.signature_token_too_long': 'Signature data is invalid. Please try confirming again.',
  'handover.not_participant': "You don't have permission to access this inspection.",
  'handover.role_mismatch': "Your account role doesn't match this confirmation step. Refresh and retry.",
  'handover.not_found': 'Inspection record not found. Start a new inspection if eligible.',
  'handover.already_exists': 'An inspection has already been started. Loading the existing record.',
  'handover.booking_not_ready_for_pickup': 'Complete payment before starting the pickup inspection.',
  'handover.booking_not_in_progress': 'Return inspection is only available while the trip is in progress.',
  'handover.pickup_too_early': 'Pickup inspection opens 2 hours before the scheduled start time.',
  'handover.booking_window_expired':
    'The rental period has already ended, so pickup inspection can no longer start.',
  'handover.immutable': 'This inspection is already finalized and can no longer be edited.',
  'handover.already_confirmed': 'You or both parties have already confirmed this inspection. Refreshing status.',
  'handover.concurrent_photo_upload': 'Another upload for this angle just finished. Please refresh or retry.',
  'handover.concurrent_confirmation': 'The other party just updated this inspection. Refresh and try again.',

  // Notifications
  'notifications.invalid_paging': 'Invalid pagination settings. Resetting to page 1.',
  'notification.invalid_user': 'User information is missing. Please sign in again.',
  'notification.invalid_content': 'Notification message cannot be empty.',
  'notification.invalid_subject': 'Subject must be 256 characters or fewer.',
  'notification.invalid_dedup_key': 'Could not process notification request. Please try again.',
  'notification.invalid_state': "This notification has already been sent and can't be modified.",

  // Payments & Deposits
  'deposit.invalid_booking': 'Missing booking reference. Please reopen from the trip page.',
  'deposit.invalid_amount': 'Deposit amount must be greater than 0.',
  'deposit.invalid_deduction': 'Deduction amount must be greater than 0.',
  'deposit.invalid_deduct_amount': 'Deduction amount must be greater than 0.',
  'deposit.deduction_exceeds_amount': 'Deduction cannot exceed the held deposit amount.',
  'deposit.invalid_percent': 'Refund percentage must be between 0% and 100%.',
  'deposit.not_found': 'No security deposit record was found for this booking.',
  'deposit.frozen': 'This deposit is frozen pending dispute resolution.',
  'deposit.invalid_state': 'This deposit cannot be updated in its current status.',
  'deposit.release_window_not_elapsed': "This deposit isn't eligible for auto-release yet.",
  'payment.invalid_booking': 'Missing booking reference. Please reopen from the booking page.',
  'payment.invalid_amount': 'Payment amount must be greater than 0.',
  'payment.invalid_deposit_portion': 'Deposit portion cannot be negative.',
  'payment.deposit_exceeds_amount': 'Deposit portion cannot exceed the total payment.',
  'payment.invalid_transaction_id': 'Transaction reference is missing. Please retry.',
  'payment.invalid_method': 'Select a supported payment method (VNPay, PayPal, Stripe, or Bank Transfer).',
  'payment.invalid_refund_amount': 'Refund amount must be greater than 0.',
  'payment.refund_reason_required': 'Please enter a refund reason.',
  'payment.refund_reason_too_long': 'Refund reason must be 500 characters or fewer.',
  'payment.invalid_return_url': 'Payment redirect configuration is invalid. Please contact support.',
  'payment.invalid_order_id': 'Invalid payment order reference.',
  'payment.amount_mismatch': 'Payment amount did not match the booking total. Contact support.',
  'payment.webhook_payload_invalid': 'Payment confirmation could not be verified. Contact support if charged.',
  'payment.invalid_paypal_order_id': 'PayPal session is missing. Please start checkout again.',
  'payment.stripe_deadline_too_short':
    'Less than 30 minutes remain before payment expires—choose another payment method (e.g., VNPay, PayPal, or Bank Transfer).',
  'payment.invalid_signature': 'Payment verification signature was invalid.',
  'payment.not_participant': "You don't have permission to view this payment.",
  'payment.not_owner': 'Only the vehicle owner or an admin can manage this deposit.',
  'payment.unified_webhook_disabled': 'This webhook endpoint is disabled in this environment.',
  'payment.not_found': 'Payment record could not be found.',
  'payment.invalid_state': 'This payment cannot be updated in its current status.',
  'payment.refund_exceeds_amount': 'Refund amount exceeds what is still refundable.',
  'payment.missing_gateway_transaction_id':
    'This payment cannot be refunded online because no gateway transaction ID was recorded.',
  'payment.booking_not_payable': "This booking isn't ready for payment yet (or has already been paid/expired).",
  'payment.window_closing_soon':
    'The payment deadline is too close to start a new checkout. Refresh to check booking status.',
  'payment.concurrent_operation': 'A payment request is already processing. Wait a moment and refresh.',
  'payment.gateway_not_configured': 'This payment method is temporarily unavailable. Please choose another method.',
  'payment.gateway_failure': "The payment provider couldn't start checkout. Please try again or pick another method.",
  'payment.gateway_request_failed': 'Could not reach the payment provider. Please try again shortly.',
  'payment.paypal_capture_failed':
    "We couldn't complete your PayPal payment. Check your PayPal activity before retrying.",

  // Pricing
  'pricing.invalid_vehicle': 'Please select a vehicle.',
  'pricing.invalid_weekday_rate': 'Weekday rate must be greater than 0.',
  'pricing.invalid_weekend_rate': 'Weekend rate must be greater than 0.',
  'pricing.invalid_hourly_rate': 'Hourly rate must be greater than 0.',
  'pricing.invalid_deposit': 'Deposit amount cannot be negative.',
  'pricing.invalid_km_limit': 'Daily distance limit must be greater than 0 km.',
  'pricing.invalid_fee_amount': 'Fee amount cannot be negative.',
  'pricing.invalid_period': 'Please select pickup and return dates.',
  'pricing.period_too_long': 'Maximum rental duration is 365 days.',
  'pricing.amount_overflow': 'The calculated total is too large. Shorten the rental period or contact support.',
  'pricing.currency_mismatch': 'Make sure all rates, deposit, and fees use the same currency.',
  'policy.empty_tiers': 'Add at least one cancellation policy tier.',
  'policy.non_monotonic_refund': 'Refund % must decrease (or stay the same) as pickup gets closer.',
  'tier.invalid_hours': 'Hours before pickup cannot be negative.',
  'tier.invalid_percent': 'Refund percentage must be between 0% and 100%.',
  'pricing.owner_required': "You don't have permission to edit pricing for this vehicle.",
  'pricing.not_found': "Pricing hasn't been configured for this vehicle yet.",
  'pricing.concurrent_modification': 'Pricing was just updated elsewhere. Refresh and try again.',

  // Reporting
  'reporting.invalid_date_range': 'End date must be on or after start date.',
  'reporting.range_too_large': 'Choose a date range of 366 days or less.',
  'reporting.invalid_owner': 'Please select a valid owner.',
  'reporting.invalid_period': 'Choose a valid month (1–12) and year.',
  'reporting.forbidden_owner_access': 'You can only view revenue reports for your own account.',

  // Reviews
  'review.invalid_booking': 'You can only review a completed booking.',
  'review.invalid_paging': 'Invalid pagination settings. Resetting to page 1.',
  'review.invalid_rating': 'Select a rating from 1 to 5 stars.',
  'review.empty_content': 'Please write a short review before submitting.',
  'review.content_too_long': 'Review must be 2,000 characters or fewer.',
  'review.invalid_admin': 'Admin permissions are required to moderate reviews.',
  'review.missing_reason': 'Enter a reason for hiding this review.',
  'review.reason_too_long': 'Moderation reason must be 500 characters or fewer.',
  'review.conflicting_moderation_reasons': 'Conflicting moderation reasons submitted. Please retry.',
  'review.forbidden': 'Only the renter of a completed trip can leave a review.',
  'review.not_found': 'This review no longer exists.',
  'review.already_reviewed': "You've already submitted a review for this trip.",
  'review.invalid_state': "This review can't be moderated in its current state. Refreshing list.",
  'review.concurrency_conflict': 'This review was updated elsewhere. Refresh and try again.',

  // Search
  'search.invalid_paging': 'Invalid pagination settings. Resetting to page 1.',
  'search.invalid_price_range': 'Minimum price cannot be greater than maximum price (or negative).',
  'search.invalid_location':
    'Provide both latitude and longitude, and use a search radius greater than 0 km if specified.',
  'search.invalid_vehicle_type': 'Choose either Car or Motorbike.',
  'search.invalid_transmission': 'Choose either Auto or Manual transmission.',
  'search.invalid_date_range': 'Select both pickup and return dates, with return after pickup.',

  // Support
  'support.invalid_booking': 'Please select the booking related to this ticket.',
  'support.invalid_paging': 'Invalid pagination settings. Resetting to page 1.',
  'support.invalid_reporter': 'Please sign in again to submit a ticket.',
  'support.empty_message': 'Please enter a message.',
  'support.message_too_long': 'Message must be 4,000 characters or fewer.',
  'support.invalid_sender': 'Please sign in again to send a message.',
  'support.invalid_admin': 'Admin permissions are required for this action.',
  'support.invalid_percent': 'Deposit refund percentage must be between 0% and 100%.',
  'support.missing_resolution_note': 'Enter a ruling note before resolving this ticket.',
  'support.resolution_note_too_long': 'Resolution note must be 2,000 characters or fewer.',
  'support.attachment_key_too_long': 'Attachment reference is too long. Please re-upload the file.',
  'support.invalid_attachment_key': 'You can only attach evidence files uploaded by your own account.',
  'support.forbidden': "You don't have permission to view this support ticket.",
  'support.not_booking_participant': 'Only the renter or vehicle owner can open a ticket for this booking.',
  'support.not_found': 'This support ticket could not be found.',
  'support.invalid_state': 'Only open tickets can be moved to In Progress. Refreshing ticket.',
  'support.ticket_resolved': 'This ticket is already resolved and no longer accepts new messages.',
  'support.already_resolved': 'This ticket has already been resolved.',
  'support.concurrency_conflict': 'This ticket was just updated elsewhere. Refresh and try again.',

  // Users & Auth
  'users.invalid_paging': 'Invalid pagination settings. Resetting to page 1.',
  'users.invalid_email': 'Please enter a valid email address.',
  'users.invalid_phone': 'Please enter a valid phone number.',
  'users.invalid_password': 'Use at least 8 characters with uppercase, lowercase, and a number.',
  'users.invalid_fullname': 'Please enter your full name.',
  'users.cannot_ban_self': 'You cannot ban your own account.',
  'users.invalid_document': 'Please upload your document image first.',
  'users.document_missing': 'Upload the required document image before submitting.',
  'users.invalid_document_number': 'CCCD number must be 9 to 12 digits.',
  'users.invalid_license_number': "Driver's license (GPLX) number must be exactly 12 digits.",
  'users.invalid_license_class': "Select a valid driver's license class.",
  'users.reject_reason_required': 'Enter a rejection reason before continuing.',
  'users.invalid_tax_code': 'Enter a valid tax code (up to 64 characters) to apply as a vehicle owner.',
  'users.invalid_role_for_owner_onboarding': 'Only customer accounts can apply to become a vehicle owner.',
  'users.already_owner': 'Your account already has vehicle owner access.',
  'users.owner_onboarding_pending': 'Your owner onboarding request is already pending review.',
  'users.invalid_owner_documents': 'Please upload valid business documents before submitting.',
  'users.owner_documents_limit_exceeded': 'You can submit up to 5 business documents.',
  'users.owner_onboarding_not_found': 'Owner onboarding profile could not be found.',
  'users.owner_reject_reason_required': 'Enter a rejection reason for this owner onboarding request.',
  'users.invalid_owner_reject_reason': 'Rejection reason must be 500 characters or fewer.',
  'users.no_pending_owner_request': 'There is no pending owner application to review.',
  'users.action_token_required': 'The link is incomplete. Request a new email link.',
  'users.invalid_action_token': 'This link is invalid or has expired. Request a new one.',
  'users.unsupported_oauth_provider': "This sign-in provider isn't supported.",
  'users.invalid_credentials': 'Invalid email/phone or password.',
  'users.invalid_oauth_token': 'Could not verify your sign-in with the provider. Please try again.',
  'users.invalid_refresh_token': 'Your session has expired. Please sign in again.',
  'users.verification_required': "Verify both your CCCD and driver's license (GPLX) to continue.",
  'users.forbidden': "You don't have permission to perform this action.",
  'users.not_found': 'Account could not be found.',
  'users.document_not_found': 'This verification document could not be found.',
  'users.external_login_not_found': "This login provider isn't linked to your account.",
  'users.duplicate': 'An account with this email or phone number already exists.',
  'users.cannot_ban_admin': 'Administrator accounts cannot be banned.',
  'users.banned': 'This account is unavailable or suspended.',
  'users.oauth_email_not_verified': 'Verify your email address with the sign-in provider first.',
  'users.oauth_link_conflict':
    'An unverified account already uses this email. Verify it first, then link this provider in account settings.',
  'users.external_login_already_linked': 'This provider account is already linked.',
  'users.cannot_unlink_last_login': 'Set a password before removing your last sign-in method.',
}

export function getApiErrorCode(error: unknown): string | undefined {
  return isAxiosError<ApiError>(error) ? error.response?.data?.errorCode : undefined
}

export function resolveApiErrorMessage(
  error: unknown,
  fallback = 'An error occurred. Please try again.'
): string {
  if (!isAxiosError<ApiError>(error)) {
    return error instanceof Error && error.message ? error.message : fallback
  }

  const data = error.response?.data
  const code = data?.errorCode

  if (code === 'rate_limit.exceeded') {
    const retryAfter = error.response?.headers?.['retry-after']
    const rawSeconds = typeof retryAfter === 'string'
      ? Number.isFinite(Number(retryAfter))
        ? Number(retryAfter)
        : (Date.parse(retryAfter) - Date.now()) / 1000
      : typeof retryAfter === 'number'
        ? retryAfter
        : NaN
    const seconds = Number.isFinite(rawSeconds) && rawSeconds > 0 ? Math.max(1, Math.ceil(rawSeconds)) : undefined
    return seconds
      ? `Too many requests. Please try again in about ${seconds} seconds.`
      : ERROR_CODE_MESSAGES[code]
  }

  if (code && PREFER_DETAIL_CODES.has(code) && data?.detail) {
    return data.detail
  }

  if (code && ERROR_CODE_MESSAGES[code]) {
    return ERROR_CODE_MESSAGES[code]
  }

  if (error.response?.status === 502 && !data?.detail && !data?.title) {
    return 'A payment or file service is temporarily unavailable. Please try again shortly.'
  }

  if (error.response?.status === 500 && !data?.detail && !data?.title) {
    return 'Something went wrong on the server. Please try again shortly.'
  }

  return data?.detail ?? data?.message ?? data?.title ?? error.message ?? fallback
}
