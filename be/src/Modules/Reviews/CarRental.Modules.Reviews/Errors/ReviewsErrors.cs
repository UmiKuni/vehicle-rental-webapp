using CarRental.BuildingBlocks.Results;

namespace CarRental.Modules.Reviews.Errors;

internal static class ReviewsErrors
{
    public static Error InvalidBooking => Error.Validation("review.invalid_booking", "Reviewable booking context is required.");
    public static Error NotFound => Error.NotFound("review.not_found", "Review was not found.");
    public static Error InvalidPaging => Error.Validation("review.invalid_paging", "Page must be at least 1 and page size must be between 1 and 100.");

    public static Error Unauthorized => Error.Forbidden("review.forbidden", "Only the renter who completed the trip can review this vehicle.");

    public static Error AlreadyReviewed => Error.Conflict("review.already_reviewed", "This booking has already been reviewed.");

    public static Error InvalidRating => Error.Validation("review.invalid_rating", "Rating must be between 1 and 5 stars.");

    public static Error EmptyContent => Error.Validation("review.empty_content", "Review content cannot be empty.");

    public static Error InvalidAdmin => Error.Validation("review.invalid_admin", "Admin ID is required for moderation.");

    public static Error MissingReason => Error.Validation("review.missing_reason", "A moderation reason is required to hide a review.");

    public static Error InvalidState => Error.Conflict("review.invalid_state", "Review is not in a state that allows this moderation action.");

    public static Error ContentTooLong => Error.Validation("review.content_too_long", "Review content must not exceed 2000 characters.");

    public static Error ReasonTooLong => Error.Validation("review.reason_too_long", "Moderation reason must not exceed 500 characters.");

    public static Error ConcurrencyConflict => Error.Conflict("review.concurrency_conflict", "The review or rating summary was modified concurrently. Please retry.");

}
