using CarRental.Modules.Availability.Contracts.Dtos;
using CarRental.Modules.Availability.Entities;
using CarRental.Modules.Availability.Errors;
using FluentValidation;

namespace CarRental.Modules.Availability.Validators;

internal sealed class BlockScheduleRequestValidator : AbstractValidator<BlockScheduleRequest>
{
    public BlockScheduleRequestValidator()
    {
        RuleFor(x => x.StartTime)
            .NotEmpty()
            .WithErrorCode(AvailabilityErrors.InvalidRange.Code)
            .WithMessage(AvailabilityErrors.InvalidRange.Message);

        RuleFor(x => x.EndTime)
            .NotEmpty()
            .WithErrorCode(AvailabilityErrors.InvalidRange.Code)
            .WithMessage(AvailabilityErrors.InvalidRange.Message)
            .GreaterThan(x => x.StartTime)
            .WithErrorCode(AvailabilityErrors.InvalidRange.Code)
            .WithMessage(AvailabilityErrors.InvalidRange.Message);

        RuleFor(x => x.Type)
            .Must(type => type is null || VehicleCalendar.IsBlockEntryType(type.Value))
            .WithErrorCode(AvailabilityErrors.InvalidBlockType.Code)
            .WithMessage(AvailabilityErrors.InvalidBlockType.Message);

        RuleFor(x => x.Reason)
            .MaximumLength(500)
            .When(x => x.Reason is not null)
            .WithErrorCode(AvailabilityErrors.ReasonTooLong.Code)
            .WithMessage(AvailabilityErrors.ReasonTooLong.Message);
    }
}
