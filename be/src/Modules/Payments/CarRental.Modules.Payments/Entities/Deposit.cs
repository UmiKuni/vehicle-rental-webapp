using CarRental.Modules.Payments.Errors;
using CarRental.BuildingBlocks.Domain;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Payments.Contracts.Enums;

namespace CarRental.Modules.Payments.Entities;

internal class Deposit : AggregateRoot<DepositId>
{
    public static readonly TimeSpan PostReturnDisputeWindow = TimeSpan.FromHours(48);

    public Guid BookingId { get; private set; }
    public Money Amount { get; private set; } = null!;
    public DepositStatus Status { get; private set; }
    public Money DeductedAmount { get; private set; } = null!;
    public DateTimeOffset? ReleaseAfter { get; private set; }
    public bool IsFrozen { get; private set; }
    public DateTimeOffset? SettledAt { get; private set; }
    public string? Notes { get; private set; }

    public bool CanBeReleased => Status == DepositStatus.Held && !IsFrozen;

    private Deposit() { }

    private Deposit(
        DepositId id,
        Guid bookingId,
        Money amount,
        DateTimeOffset now)
    {
        Id = id;
        BookingId = bookingId;
        Amount = amount;
        Status = DepositStatus.Held;
        DeductedAmount = Money.Zero();
        IsFrozen = false;
        ReleaseAfter = null;
    }

    public static Result<Deposit> Hold(Guid bookingId, Money amount, DateTimeOffset now)
    {
        if (bookingId == Guid.Empty)
            return Result.Failure<Deposit>(PaymentsErrors.DepositInvalidBooking);

        if (amount == null || amount.Amount <= 0)
            return Result.Failure<Deposit>(PaymentsErrors.DepositInvalidAmount);

        return Result.Success(new Deposit(DepositId.New(), bookingId, amount, now));
    }

    public Money GetRefundedAmount() => Status switch
    {
        DepositStatus.Released or DepositStatus.Deducted =>
            Money.Of(Math.Max(0L, Amount.Amount - (DeductedAmount?.Amount ?? 0L)), Amount.Currency),
        _ => Money.Zero(Amount.Currency)
    };

    public Result Freeze()
    {
        if (Status != DepositStatus.Held)
            return PaymentsErrors.DepositInvalidState("Held", Status);

        IsFrozen = true;
        return Result.Success();
    }

    public Result Unfreeze()
    {
        if (Status != DepositStatus.Held)
            return PaymentsErrors.DepositInvalidState("Held", Status);

        IsFrozen = false;
        return Result.Success();
    }

    public Result SetReleaseAfter(DateTimeOffset releaseAfter)
    {
        if (Status != DepositStatus.Held)
            return PaymentsErrors.DepositInvalidState("Held", Status);

        ReleaseAfter = releaseAfter;
        return Result.Success();
    }

    public Result ScheduleAutoReleaseAfterReturn(DateTimeOffset returnConfirmedAt) =>
        SetReleaseAfter(returnConfirmedAt.Add(PostReturnDisputeWindow));

    public Result AutoRelease(DateTimeOffset now)
    {
        if (Status != DepositStatus.Held)
            return PaymentsErrors.DepositInvalidState("Held", Status);

        if (IsFrozen)
            return PaymentsErrors.Frozen;

        if (!ReleaseAfter.HasValue || ReleaseAfter.Value > now)
            return PaymentsErrors.ReleaseWindowNotElapsed;

        return Release(now, "Auto-released after 48-hour post-return window");
    }

    public Result Release(DateTimeOffset now, string? note = null)
    {
        if (Status != DepositStatus.Held)
            return Result.Failure(PaymentsErrors.DepositInvalidState("Held", Status));

        if (IsFrozen)
            return Result.Failure(PaymentsErrors.Frozen);

        Status = DepositStatus.Released;
        Notes = NormalizeNote(note);
        SettledAt = now;
        return Result.Success();
    }

    public Result ApplyPendingDeduction(Money amount, string? reason = null)
    {
        if (Status != DepositStatus.Held)
            return Result.Failure(PaymentsErrors.DepositInvalidState("Held", Status));

        if (IsFrozen)
            return Result.Failure(PaymentsErrors.Frozen);

        if (amount is null || amount.Amount <= 0)
            return Result.Failure(PaymentsErrors.InvalidDeduction);

        var current = DeductedAmount?.Amount ?? 0L;
        var updated = Math.Min(Amount.Amount, current + amount.Amount);
        DeductedAmount = Money.Of(updated, Amount.Currency);

        var trimmedReason = NormalizeNote(reason);
        if (trimmedReason is not null)
        {
            Notes = string.IsNullOrWhiteSpace(Notes)
                ? trimmedReason
                : NormalizeNote($"{Notes}; {trimmedReason}");
        }

        return Result.Success();
    }

    public Result Deduct(Money amount, DateTimeOffset now, string? reason = null)
    {
        if (Status != DepositStatus.Held)
            return Result.Failure(PaymentsErrors.DepositInvalidState("Held", Status));

        if (IsFrozen)
            return Result.Failure(PaymentsErrors.Frozen);

        if (amount == null || amount.Amount <= 0)
            return Result.Failure(PaymentsErrors.InvalidDeduction);

        if (amount.Amount > Amount.Amount)
            return Result.Failure(PaymentsErrors.DeductionExceedsAmount);

        Status = DepositStatus.Deducted;
        DeductedAmount = amount;
        Notes = NormalizeNote(reason);
        SettledAt = now;
        return Result.Success();
    }

    public Result Forfeit(DateTimeOffset now, string? reason = null)
    {
        if (Status != DepositStatus.Held)
            return Result.Failure(PaymentsErrors.DepositInvalidState("Held", Status));

        if (IsFrozen)
            return Result.Failure(PaymentsErrors.Frozen);

        Status = DepositStatus.Forfeited;
        DeductedAmount = Amount;
        Notes = NormalizeNote(reason);
        SettledAt = now;
        return Result.Success();
    }

    private static string? NormalizeNote(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        return trimmed.Length > 500 ? trimmed[..500] : trimmed;
    }

    public Result SettleByRuling(int depositToCustomerPercent, DateTimeOffset now)
    {
        if (depositToCustomerPercent < 0 || depositToCustomerPercent > 100)
            return Result.Failure(PaymentsErrors.InvalidPercent);

        if (Status != DepositStatus.Held)
            return Result.Failure(PaymentsErrors.DepositInvalidState("Held", Status));

        IsFrozen = false;

        if (depositToCustomerPercent == 100)
        {
            return Release(now);
        }

        if (depositToCustomerPercent == 0)
        {
            return Forfeit(now);
        }

        // Remaining percent is deducted and retained for owner/platform compensation
        var ownerPercent = 100 - depositToCustomerPercent;
        var deduction = Amount.Percent(ownerPercent);
        return Deduct(deduction, now);
    }
}
