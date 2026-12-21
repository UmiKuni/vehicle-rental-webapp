using CarRental.Modules.Payments.Contracts.Dtos;
using CarRental.Modules.Payments.Contracts.Enums;
using CarRental.Modules.Payments.Errors;
using FluentValidation;

namespace CarRental.Modules.Payments.Validators;

internal sealed class InitiatePaymentRequestValidator : AbstractValidator<InitiatePaymentRequest>
{
    public InitiatePaymentRequestValidator()
    {
        RuleFor(x => x.BookingId)
            .NotEmpty()
            .WithErrorCode(PaymentsErrors.InvalidBooking.Code)
            .WithMessage(PaymentsErrors.InvalidBooking.Message);

        RuleFor(x => x.Method)
            .Must(BeValidPaymentMethod)
            .WithErrorCode(PaymentsErrors.InvalidMethod.Code)
            .WithMessage(PaymentsErrors.InvalidMethod.Message);

        RuleFor(x => x.ReturnUrl)
            .Must(BeValidReturnUrl)
            .WithErrorCode(PaymentsErrors.InvalidReturnUrl.Code)
            .WithMessage(PaymentsErrors.InvalidReturnUrl.Message);
    }

    private static bool BeValidPaymentMethod(string? method) =>
        !string.IsNullOrWhiteSpace(method)
        && !int.TryParse(method, out _)
        && Enum.TryParse<PaymentMethod>(method.Trim(), ignoreCase: true, out var parsed)
        && Enum.IsDefined(parsed);

    private static bool BeValidReturnUrl(string? returnUrl) =>
        !string.IsNullOrWhiteSpace(returnUrl)
        && Uri.TryCreate(returnUrl.Trim(), UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}

internal sealed class RefundPaymentRequestValidator : AbstractValidator<RefundPaymentRequest>
{
    public RefundPaymentRequestValidator()
    {
        RuleFor(x => x.Amount)
            .GreaterThan(0m)
            .WithErrorCode(PaymentsErrors.InvalidRefundAmount.Code)
            .WithMessage(PaymentsErrors.InvalidRefundAmount.Message);

        RuleFor(x => x.Reason)
            .Must(r => !string.IsNullOrWhiteSpace(r))
            .WithErrorCode(PaymentsErrors.RefundReasonRequired.Code)
            .WithMessage(PaymentsErrors.RefundReasonRequired.Message)
            .MaximumLength(500)
            .WithErrorCode(PaymentsErrors.RefundReasonTooLong.Code)
            .WithMessage(PaymentsErrors.RefundReasonTooLong.Message);
    }
}

internal sealed class ReleaseDepositRequestValidator : AbstractValidator<ReleaseDepositRequest>
{
    public ReleaseDepositRequestValidator()
    {
        RuleFor(x => x.Note)
            .MaximumLength(500)
            .When(x => x.Note is not null);
    }
}

internal sealed class DeductDepositRequestValidator : AbstractValidator<DeductDepositRequest>
{
    public DeductDepositRequestValidator()
    {
        RuleFor(x => x.DeductAmount)
            .GreaterThan(0m)
            .WithErrorCode(PaymentsErrors.InvalidDeductAmount.Code)
            .WithMessage(PaymentsErrors.InvalidDeductAmount.Message);

        RuleFor(x => x.Reason)
            .MaximumLength(500)
            .When(x => x.Reason is not null);
    }
}

internal sealed class CapturePayPalOrderRequestValidator : AbstractValidator<CapturePayPalOrderRequest>
{
    public CapturePayPalOrderRequestValidator()
    {
        RuleFor(x => x.OrderId)
            .Must(id => !string.IsNullOrWhiteSpace(id))
            .WithErrorCode(PaymentsErrors.InvalidPayPalOrderId.Code)
            .WithMessage(PaymentsErrors.InvalidPayPalOrderId.Message);
    }
}
