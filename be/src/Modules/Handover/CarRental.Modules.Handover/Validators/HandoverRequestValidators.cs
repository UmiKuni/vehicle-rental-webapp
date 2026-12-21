using CarRental.BuildingBlocks.Storage;
using CarRental.Modules.Handover.Contracts.Dtos;
using CarRental.Modules.Handover.Contracts.Enums;
using CarRental.Modules.Handover.Errors;
using FluentValidation;

namespace CarRental.Modules.Handover.Validators;

internal sealed class CreateHandoverRequestValidator : AbstractValidator<CreateHandoverRequest>
{
    public CreateHandoverRequestValidator()
    {
        RuleFor(x => x.BookingId)
            .NotEmpty()
            .WithErrorCode(HandoverErrors.InvalidContext.Code)
            .WithMessage(HandoverErrors.InvalidContext.Message);

        RuleFor(x => x.Type)
            .Must(HandoverValidationRules.BeValidEnum<HandoverType>)
            .WithErrorCode(HandoverErrors.InvalidType.Code)
            .WithMessage(HandoverErrors.InvalidType.Message);
    }
}

internal sealed class UpdateVehicleConditionRequestValidator : AbstractValidator<UpdateVehicleConditionRequest>
{
    public UpdateVehicleConditionRequestValidator()
    {
        RuleFor(x => x.Odo)
            .GreaterThanOrEqualTo(0)
            .WithErrorCode(HandoverErrors.InvalidOdometer.Code)
            .WithMessage(HandoverErrors.InvalidOdometer.Message);

        RuleFor(x => x.FuelLevel)
            .InclusiveBetween(0, 100)
            .WithErrorCode(HandoverErrors.InvalidFuel.Code)
            .WithMessage(HandoverErrors.InvalidFuel.Message);

        RuleFor(x => x.DamageNote)
            .MaximumLength(1000)
            .When(x => x.DamageNote is not null)
            .WithErrorCode(HandoverErrors.DamageNoteTooLong.Code)
            .WithMessage(HandoverErrors.DamageNoteTooLong.Message);
    }
}

internal sealed class UploadHandoverPhotoRequestValidator : AbstractValidator<UploadHandoverPhotoRequest>
{
    public UploadHandoverPhotoRequestValidator()
    {
        RuleFor(x => x.Corner)
            .Must(HandoverValidationRules.BeValidEnum<PhotoCorner>)
            .WithErrorCode(HandoverErrors.InvalidCorner.Code)
            .WithMessage(HandoverErrors.InvalidCorner.Message);

        RuleFor(x => x.StorageKey)
            .Must(k => !string.IsNullOrWhiteSpace(k)
                       && k.Trim().Length <= Entities.Handover.MaxStorageKeyLength
                       && !k.Trim().Any(c => char.IsWhiteSpace(c) || c is '?' or '#' or '%')
                       && StorageValidation.ValidateStorageKey(k.Trim()).IsSuccess)
            .WithErrorCode(HandoverErrors.InvalidPhoto.Code)
            .WithMessage(HandoverErrors.InvalidPhoto.Message);

        RuleFor(x => x.FileHash)
            .Must(Entities.Handover.IsValidSha256Hex)
            .WithErrorCode(HandoverErrors.MissingHash.Code)
            .WithMessage(HandoverErrors.MissingHash.Message);
    }
}

internal sealed class ConfirmHandoverRequestValidator : AbstractValidator<ConfirmHandoverRequest>
{
    public ConfirmHandoverRequestValidator()
    {
        RuleFor(x => x.ConfirmedByRole)
            .Must(BeValidConfirmationRole)
            .WithErrorCode(HandoverErrors.InvalidRole.Code)
            .WithMessage(HandoverErrors.InvalidRole.Message);

        RuleFor(x => x.SignatureToken)
            .MaximumLength(256)
            .When(x => x.SignatureToken is not null)
            .WithErrorCode(HandoverErrors.SignatureTokenTooLong.Code)
            .WithMessage(HandoverErrors.SignatureTokenTooLong.Message);
    }

    private static bool BeValidConfirmationRole(string? role) =>
        Entities.Handover.TryParseConfirmationRole(role, out _);
}

internal static class HandoverValidationRules
{
    public static bool BeValidEnum<TEnum>(string? value) where TEnum : struct, Enum =>
        !string.IsNullOrWhiteSpace(value)
        && !int.TryParse(value, out _)
        && Enum.TryParse<TEnum>(value.Trim(), ignoreCase: true, out var parsed)
        && Enum.IsDefined(parsed);
}
