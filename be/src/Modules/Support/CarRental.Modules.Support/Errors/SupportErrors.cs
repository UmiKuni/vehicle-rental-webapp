using CarRental.BuildingBlocks.Results;

namespace CarRental.Modules.Support.Errors;

internal static class SupportErrors
{
    public static Error InvalidBooking => Error.Validation("support.invalid_booking", "Booking ID is required.");
    public static Error NotFound => Error.NotFound("support.not_found", "Support ticket was not found.");
    public static Error Forbidden => Error.Forbidden("support.forbidden", "You are not allowed to access this support ticket.");
    public static Error NotBookingParticipant => Error.Forbidden("support.not_booking_participant", "Only booking participants can open a support ticket.");
    public static Error InvalidPaging => Error.Validation("support.invalid_paging", "Page must be at least 1 and page size must be between 1 and 100.");

    public static Error InvalidReporter => Error.Validation("support.invalid_reporter", "Reporter ID is required.");

    public static Error EmptyMessage => Error.Validation("support.empty_message", "Message content cannot be empty.");

    public static Error TicketResolved => Error.Conflict("support.ticket_resolved", "Cannot add messages to a resolved ticket.");

    public static Error InvalidSender => Error.Validation("support.invalid_sender", "Sender ID is required.");

    public static Error InvalidAdmin => Error.Validation("support.invalid_admin", "Admin ID is required.");

    public static Error AlreadyResolved => Error.Conflict("support.already_resolved", "Ticket has already been resolved.");

    public static Error InvalidPercent => Error.Validation("support.invalid_percent", "Customer deposit refund percentage must be between 0 and 100.");

    public static Error MissingResolutionNote => Error.Validation("support.missing_resolution_note", "Resolution ruling note is required.");

    public static Error MessageTooLong => Error.Validation("support.message_too_long", "Message content must not exceed 4000 characters.");

    public static Error AttachmentKeyTooLong => Error.Validation("support.attachment_key_too_long", "Attachment key must not exceed 500 characters.");

    public static Error InvalidAttachmentKey => Error.Validation("support.invalid_attachment_key", "Attachment key must belong to an evidence upload created by this user.");

    public static Error ResolutionNoteTooLong => Error.Validation("support.resolution_note_too_long", "Resolution ruling note must not exceed 2000 characters.");

    public static Error ConcurrencyConflict => Error.Conflict("support.concurrency_conflict", "The support ticket was modified concurrently. Please reload and try again.");

}
