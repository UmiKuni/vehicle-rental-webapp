using CarRental.Modules.Bookings.Contracts.Dtos;
using CarRental.Modules.Bookings.Contracts.Enums;
using CarRental.Modules.Bookings.Entities;
using CarRental.Modules.Bookings.Errors;
using FluentValidation;

namespace CarRental.Modules.Bookings.Validators;

internal sealed class CreateBookingRequestValidator : AbstractValidator<CreateBookingRequest>
{
    public CreateBookingRequestValidator()
    {
        RuleFor(x => x.VehicleId)
            .NotEmpty()
            .WithErrorCode(BookingsErrors.InvalidVehicle.Code)
            .WithMessage(BookingsErrors.InvalidVehicle.Message);

        RuleFor(x => x.StartTime)
            .NotEmpty()
            .WithErrorCode(BookingsErrors.InvalidPeriod.Code)
            .WithMessage(BookingsErrors.InvalidPeriod.Message);

        RuleFor(x => x.EndTime)
            .NotEmpty()
            .WithErrorCode(BookingsErrors.InvalidPeriod.Code)
            .WithMessage(BookingsErrors.InvalidPeriod.Message)
            .GreaterThan(x => x.StartTime)
            .When(x => x.StartTime != default && x.EndTime != default)
            .WithErrorCode(BookingsErrors.InvalidDuration.Code)
            .WithMessage(BookingsErrors.InvalidDuration.Message);

        RuleFor(x => x.PickupLocation)
            .Must(loc => !string.IsNullOrWhiteSpace(loc))
            .WithErrorCode(BookingsErrors.InvalidLocation.Code)
            .WithMessage(BookingsErrors.InvalidLocation.Message)
            .MaximumLength(500)
            .WithErrorCode(BookingsErrors.InvalidLocation.Code)
            .WithMessage("Pickup location must not exceed 500 characters.");

        RuleFor(x => x.Purpose)
            .Must(p => Booking.TryParseRentalPurpose(p, out _))
            .WithErrorCode(BookingsErrors.InvalidRentalPurpose.Code)
            .WithMessage(BookingsErrors.InvalidRentalPurpose.Message);

        RuleFor(x => x.PurposeNote)
            .Must(n => !string.IsNullOrWhiteSpace(n))
            .When(x => Booking.TryParseRentalPurpose(x.Purpose, out var parsed) && parsed == RentalPurpose.Other)
            .WithErrorCode(BookingsErrors.PurposeNoteRequired.Code)
            .WithMessage(BookingsErrors.PurposeNoteRequired.Message);

        RuleFor(x => x.PurposeNote)
            .Must(n => n!.Trim().Length <= Booking.MaxPurposeNoteLength)
            .When(x => !string.IsNullOrWhiteSpace(x.PurposeNote))
            .WithErrorCode(BookingsErrors.PurposeNoteTooLong.Code)
            .WithMessage(BookingsErrors.PurposeNoteTooLong.Message);
    }
}

internal sealed class RejectBookingRequestValidator : AbstractValidator<RejectBookingRequest>
{
    public RejectBookingRequestValidator()
    {
        RuleFor(x => x.Reason)
            .Must(r => !string.IsNullOrWhiteSpace(r))
            .WithErrorCode(BookingsErrors.ReasonRequired.Code)
            .WithMessage(BookingsErrors.ReasonRequired.Message)
            .MaximumLength(450)
            .WithErrorCode(BookingsErrors.ReasonRequired.Code)
            .WithMessage("Reason must not exceed 450 characters.");
    }
}

internal sealed class CancelBookingRequestValidator : AbstractValidator<CancelBookingRequest>
{
    public CancelBookingRequestValidator()
    {
        RuleFor(x => x.Reason)
            .Must(r => !string.IsNullOrWhiteSpace(r))
            .WithErrorCode(BookingsErrors.ReasonRequired.Code)
            .WithMessage(BookingsErrors.ReasonRequired.Message)
            .MaximumLength(450)
            .WithErrorCode(BookingsErrors.ReasonRequired.Code)
            .WithMessage("Reason must not exceed 450 characters.");
    }
}

internal sealed class AdminCancelBookingRequestValidator : AbstractValidator<AdminCancelBookingRequest>
{
    public AdminCancelBookingRequestValidator()
    {
        RuleFor(x => x.Reason)
            .Must(r => !string.IsNullOrWhiteSpace(r))
            .WithErrorCode(BookingsErrors.ReasonRequired.Code)
            .WithMessage(BookingsErrors.ReasonRequired.Message)
            .MaximumLength(450)
            .WithErrorCode(BookingsErrors.ReasonRequired.Code)
            .WithMessage("Reason must not exceed 450 characters.");

        RuleFor(x => x.PenaltyParty)
            .Must(Booking.IsValidPenaltyParty)
            .When(x => !string.IsNullOrWhiteSpace(x.PenaltyParty))
            .WithErrorCode(BookingsErrors.InvalidPenaltyParty.Code)
            .WithMessage(BookingsErrors.InvalidPenaltyParty.Message);
    }
}
