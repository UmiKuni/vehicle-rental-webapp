using CarRental.Modules.Bookings.Errors;
using CarRental.BuildingBlocks.Domain;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Bookings.Contracts.Enums;

namespace CarRental.Modules.Bookings.Entities;

internal class Booking : AggregateRoot<BookingId>
{
    public static readonly TimeSpan PendingHoldDuration = TimeSpan.FromHours(12);
    public static readonly TimeSpan PaymentWindowDuration = TimeSpan.FromHours(2);
    public static readonly TimeSpan MinLeadTime = TimeSpan.FromHours(15);
    public static readonly TimeSpan MinRentalDuration = TimeSpan.FromHours(4);
    public static readonly TimeSpan MaxAdvanceBookingHorizon = TimeSpan.FromDays(30);
    public static readonly TimeSpan PickupEarlyGraceWindow = TimeSpan.FromHours(2);
    public const int MaxPurposeNoteLength = 500;
    public static readonly IReadOnlyList<string> AllowedPenaltyParties = ["Customer", "Owner", "None"];

    private readonly List<BookingLineItem> _lineItems = new();
    private readonly List<BookingStatusHistory> _statusHistory = new();

    public Guid CustomerId { get; private set; }
    public Guid OwnerId { get; private set; }
    public Guid VehicleId { get; private set; }
    public BookingStatus Status { get; private set; }
    public DateTimeOffset StartTime { get; private set; }
    public DateTimeOffset EndTime { get; private set; }
    public string PickupLocation { get; private set; } = string.Empty;
    public RentalPurpose Purpose { get; private set; }
    public string? PurposeNote { get; private set; }
    public DateTimeOffset? PaymentDeadline { get; private set; }
    public int? KmLimitPerDay { get; private set; }
    public Money? OverKmFeePerKm { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public CancellationPolicySnapshot? PolicySnapshot { get; private set; }

    public IReadOnlyCollection<BookingLineItem> LineItems => _lineItems.AsReadOnly();
    public IReadOnlyCollection<BookingStatusHistory> StatusHistory => _statusHistory.AsReadOnly();

    private Booking() { }

    private Booking(
        BookingId id,
        Guid customerId,
        Guid ownerId,
        Guid vehicleId,
        DateTimeRange period,
        string pickupLocation,
        RentalPurpose purpose,
        string? purposeNote,
        IEnumerable<BookingLineItem> lineItems,
        CancellationPolicySnapshot policy,
        DateTimeOffset now,
        int? kmLimitPerDay = null,
        Money? overKmFeePerKm = null)
    {
        Id = id;
        CustomerId = customerId;
        OwnerId = ownerId;
        VehicleId = vehicleId;
        Status = BookingStatus.Pending;
        StartTime = period.Start;
        EndTime = period.End;
        PickupLocation = pickupLocation.Trim();
        Purpose = purpose;
        PurposeNote = purposeNote;
        KmLimitPerDay = kmLimitPerDay;
        OverKmFeePerKm = overKmFeePerKm;
        CreatedAt = now;
        UpdatedAt = now;
        PolicySnapshot = policy;

        _lineItems.AddRange(lineItems);
        _statusHistory.Add(new BookingStatusHistory(Guid.CreateVersion7(), id, BookingStatus.Pending, now, "Booking requested"));
    }

    public static bool TryParseRentalPurpose(string? value, out RentalPurpose parsed)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            parsed = RentalPurpose.Personal;
            return true;
        }

        var trimmed = value.Trim();
        if (int.TryParse(trimmed, out _))
        {
            parsed = default;
            return false;
        }

        return Enum.TryParse(trimmed, ignoreCase: true, out parsed) && Enum.IsDefined(parsed);
    }

    public static bool IsValidPenaltyParty(string? penaltyParty)
    {
        if (string.IsNullOrWhiteSpace(penaltyParty))
            return true;

        var trimmed = penaltyParty.Trim();
        return AllowedPenaltyParties.Any(p => string.Equals(p, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    internal static Result ValidateCreateInput(Guid customerId, Guid vehicleId)
    {
        if (customerId == Guid.Empty)
            return BookingsErrors.InvalidCustomer;

        if (vehicleId == Guid.Empty)
            return BookingsErrors.InvalidVehicle;

        return Result.Success();
    }

    public static Result<Booking> Request(
        Guid customerId,
        Guid ownerId,
        Guid vehicleId,
        DateTimeRange period,
        string pickupLocation,
        Money quoteTotal,
        Money? cleaningFee,
        Money depositAmount,
        IEnumerable<CancellationRefundTierInput>? policyTiers,
        DateTimeOffset now,
        BookingId? bookingId = null,
        RentalPurpose purpose = RentalPurpose.Personal,
        string? purposeNote = null,
        int? kmLimitPerDay = null,
        Money? overKmFeePerKm = null)
    {
        var inputValidation = ValidateCreateInput(customerId, vehicleId);
        if (inputValidation.IsFailure)
            return inputValidation.Error;

        if (ownerId == Guid.Empty)
            return BookingsErrors.InvalidOwner;

        if (customerId == ownerId)
            return BookingsErrors.CustomerIsOwner;

        if (period == null)
            return BookingsErrors.InvalidPeriod;

        if (period.Start <= now)
            return BookingsErrors.StartInPast;

        if (period.Start < now.Add(MinLeadTime))
            return BookingsErrors.StartTooSoon;

        if (period.Start > now.Add(MaxAdvanceBookingHorizon))
            return BookingsErrors.BookingTooFarInAdvance;

        if (period.End <= period.Start)
            return BookingsErrors.InvalidDuration;

        if (period.Duration < MinRentalDuration)
            return BookingsErrors.DurationTooShort;

        if (string.IsNullOrWhiteSpace(pickupLocation))
            return BookingsErrors.InvalidLocation;

        if (!Enum.IsDefined(purpose))
            return BookingsErrors.InvalidRentalPurpose;

        var normalizedNote = string.IsNullOrWhiteSpace(purposeNote) ? null : purposeNote.Trim();
        if (purpose == RentalPurpose.Other && normalizedNote is null)
            return BookingsErrors.PurposeNoteRequired;

        if (normalizedNote is not null && normalizedNote.Length > MaxPurposeNoteLength)
            return BookingsErrors.PurposeNoteTooLong;

        if (quoteTotal is null || quoteTotal.Amount <= 0)
            return BookingsErrors.MissingRentItem;

        if (depositAmount is null)
            return BookingsErrors.MissingDepositItem;

        var id = bookingId ?? BookingId.New();
        var cleaningAmount = cleaningFee is not null && cleaningFee.Amount > 0 ? cleaningFee.Amount : 0L;
        var rentAmount = Math.Max(0L, quoteTotal.Amount - cleaningAmount);

        var lineItems = new List<BookingLineItem>
        {
            new(Guid.CreateVersion7(), id, BookingLineItemType.Rent, Money.Of(rentAmount, quoteTotal.Currency))
        };

        if (cleaningAmount > 0)
        {
            lineItems.Add(new BookingLineItem(
                Guid.CreateVersion7(),
                id,
                BookingLineItemType.CleaningFee,
                Money.Of(cleaningAmount, cleaningFee!.Currency)));
        }

        var normalizedDeposit = depositAmount.Amount > 0
            ? depositAmount
            : Money.Zero(depositAmount.Currency);
        lineItems.Add(new BookingLineItem(
            Guid.CreateVersion7(),
            id,
            BookingLineItemType.Deposit,
            normalizedDeposit));

        var policy = CancellationPolicySnapshot.CreateFromRefundTiers(id, policyTiers);
        return new Booking(
            id,
            customerId,
            ownerId,
            vehicleId,
            period,
            pickupLocation,
            purpose,
            normalizedNote,
            lineItems,
            policy,
            now,
            kmLimitPerDay,
            overKmFeePerKm);
    }

    public Result Approve(Guid ownerId, DateTimeOffset now)
    {
        if (ownerId != OwnerId)
            return BookingsErrors.NotOwner;

        if (Status != BookingStatus.Pending)
            return BookingsErrors.InvalidState(nameof(BookingStatus.Pending), Status);

        if (now >= StartTime)
            return BookingsErrors.BookingAlreadyStarted;

        if (now.AddMinutes(1) >= StartTime)
            return BookingsErrors.BookingAlreadyStarted;

        if (IsExpiredAt(now))
            return BookingsErrors.HoldExpired;

        Status = BookingStatus.Confirmed;
        var defaultDeadline = now.Add(PaymentWindowDuration);
        PaymentDeadline = defaultDeadline < StartTime ? defaultDeadline : StartTime;
        UpdatedAt = now;

        _statusHistory.Add(new BookingStatusHistory(Guid.CreateVersion7(), Id, BookingStatus.Confirmed, now, "Approved by owner"));
        return Result.Success();
    }

    public Result Reject(Guid ownerId, string reason, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return BookingsErrors.ReasonRequired;

        if (ownerId != OwnerId)
            return BookingsErrors.NotOwner;

        if (Status != BookingStatus.Pending)
            return BookingsErrors.InvalidState(nameof(BookingStatus.Pending), Status);

        if (IsExpiredAt(now))
            return BookingsErrors.HoldExpired;

        Status = BookingStatus.Rejected;
        UpdatedAt = now;

        _statusHistory.Add(new BookingStatusHistory(Guid.CreateVersion7(), Id, BookingStatus.Rejected, now, reason.Trim()));
        return Result.Success();
    }

    public Result MarkPaid(Guid paymentId, DateTimeOffset now)
    {
        if (Status != BookingStatus.Confirmed)
            return BookingsErrors.InvalidState(nameof(BookingStatus.Confirmed), Status);

        if (IsExpiredAt(now))
            return BookingsErrors.InvalidState(nameof(BookingStatus.Confirmed), BookingStatus.Expired);

        Status = BookingStatus.Paid;
        UpdatedAt = now;

        _statusHistory.Add(new BookingStatusHistory(Guid.CreateVersion7(), Id, BookingStatus.Paid, now, $"Payment marked paid (Payment ID: {paymentId})"));
        return Result.Success();
    }

    public Guid? GetPaidPaymentId()
    {
        const string marker = "Payment ID: ";
        var paidEntry = _statusHistory
            .Where(h => h.Status == BookingStatus.Paid && !string.IsNullOrWhiteSpace(h.Reason))
            .OrderByDescending(h => h.ChangedAt)
            .FirstOrDefault();

        if (paidEntry?.Reason is null)
            return null;

        var startIndex = paidEntry.Reason.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (startIndex < 0)
            return null;

        var candidate = paidEntry.Reason[(startIndex + marker.Length)..].Trim();
        var endIndex = candidate.IndexOf(')');
        if (endIndex >= 0)
            candidate = candidate[..endIndex].Trim();

        return Guid.TryParse(candidate, out var paymentId) && paymentId != Guid.Empty
            ? paymentId
            : null;
    }

    public bool IsExpiredAt(DateTimeOffset now) => Status switch
    {
        BookingStatus.Pending => CreatedAt.Add(PendingHoldDuration) <= now,
        BookingStatus.Confirmed => PaymentDeadline.HasValue && PaymentDeadline.Value <= now,
        _ => false
    };

    public DateTimeOffset? GetHoldExpiresAt() => Status switch
    {
        BookingStatus.Pending => CreatedAt.Add(PendingHoldDuration),
        BookingStatus.Confirmed => PaymentDeadline,
        _ => null
    };

    public bool IsParticipant(Guid userId) =>
        userId != Guid.Empty && (CustomerId == userId || OwnerId == userId);

    public Result EnsureCanView(Guid actorId, bool isAdmin) =>
        isAdmin || IsParticipant(actorId) ? Result.Success() : BookingsErrors.NotParticipant;

    private string Currency => _lineItems.FirstOrDefault()?.Amount.Currency ?? Money.DefaultCurrency;

    public Money GetTotalRentAmount() =>
        _lineItems
            .Where(l => l.Type != BookingLineItemType.Deposit)
            .Aggregate(Money.Zero(Currency), (acc, item) => acc.Add(item.Amount));

    public Money GetDepositAmount() => SumLineItems(BookingLineItemType.Deposit);

    public Money GetBaseRentAndFeesAmount() =>
        SumLineItems(BookingLineItemType.Rent).Add(SumLineItems(BookingLineItemType.CleaningFee));

    public Money GetPayableAmount() => GetBaseRentAndFeesAmount().Add(GetDepositAmount());

    public Money GetTotalPaid() =>
        Status is BookingStatus.Paid or BookingStatus.InProgress or BookingStatus.Completed
            ? GetPayableAmount()
            : Money.Zero(Currency);

    public Result<CancellationOutcome> Cancel(Guid actorId, string reason, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return BookingsErrors.ReasonRequired;

        if (actorId != CustomerId)
            return BookingsErrors.NotCustomer;

        if (IsTerminalState(Status))
            return BookingsErrors.TerminalState(Status);

        if (IsExpiredAt(now))
            return BookingsErrors.HoldExpired;

        if (Status == BookingStatus.InProgress)
            return BookingsErrors.TripInProgress;

        var totalPaid = GetTotalPaid();
        var penalty = Money.Zero(Currency);
        var refundable = Money.Zero(Currency);

        if (Status == BookingStatus.Paid)
        {
            var rentAndFees = GetBaseRentAndFeesAmount();
            var depositTotal = GetDepositAmount();
            var timeUntilStart = StartTime > now ? StartTime - now : TimeSpan.Zero;

            if (PolicySnapshot != null)
            {
                var outcome = PolicySnapshot.Calculate(rentAndFees, depositTotal, timeUntilStart);
                penalty = outcome.PenaltyAmount;
                refundable = outcome.RefundableAmount;
            }
            else
            {
                penalty = rentAndFees;
                refundable = depositTotal;
            }
        }

        var trimmedReason = reason.Trim();
        Status = BookingStatus.Cancelled;
        UpdatedAt = now;

        _statusHistory.Add(new BookingStatusHistory(Guid.CreateVersion7(), Id, BookingStatus.Cancelled, now, trimmedReason));
        return new CancellationOutcome(totalPaid, penalty, refundable, trimmedReason);
    }

    public Result<CancellationOutcome> OwnerCancel(Guid ownerId, string reason, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return BookingsErrors.ReasonRequired;

        if (ownerId != OwnerId)
            return BookingsErrors.NotOwner;

        if (IsTerminalState(Status))
            return BookingsErrors.TerminalState(Status);

        if (IsExpiredAt(now))
            return BookingsErrors.HoldExpired;

        if (Status == BookingStatus.InProgress)
            return BookingsErrors.TripInProgress;

        if (Status is not (BookingStatus.Confirmed or BookingStatus.Paid))
            return BookingsErrors.InvalidState($"{nameof(BookingStatus.Confirmed)} or {nameof(BookingStatus.Paid)}", Status);

        var totalPaid = GetTotalPaid();
        var penalty = Money.Zero(Currency);
        var refundable = Status == BookingStatus.Paid ? totalPaid : Money.Zero(Currency);

        var trimmedReason = reason.Trim();
        Status = BookingStatus.Cancelled;
        UpdatedAt = now;

        _statusHistory.Add(new BookingStatusHistory(Guid.CreateVersion7(), Id, BookingStatus.Cancelled, now, $"Cancelled by owner: {trimmedReason}"));
        return new CancellationOutcome(totalPaid, penalty, refundable, trimmedReason);
    }

    public Result<CancellationOutcome> AdminCancel(
        Guid adminId,
        string reason,
        DateTimeOffset now,
        string? penaltyParty = null)
    {
        if (adminId == Guid.Empty)
            return BookingsErrors.InvalidAdmin;

        if (string.IsNullOrWhiteSpace(reason))
            return BookingsErrors.ReasonRequired;

        var normalizedParty = penaltyParty?.Trim();
        if (!IsValidPenaltyParty(normalizedParty))
            return BookingsErrors.InvalidPenaltyParty;

        if (IsTerminalState(Status))
            return BookingsErrors.TerminalState(Status);

        var totalPaid = GetTotalPaid();
        var penalty = Money.Zero(Currency);
        var refundable = Money.Zero(Currency);

        if (Status is BookingStatus.Paid or BookingStatus.InProgress)
        {
            var rentAndFees = GetBaseRentAndFeesAmount();
            var depositTotal = GetDepositAmount();

            if (string.Equals(normalizedParty, "Customer", StringComparison.OrdinalIgnoreCase))
            {
                if (Status == BookingStatus.InProgress)
                {
                    penalty = rentAndFees;
                    refundable = depositTotal;
                }
                else if (PolicySnapshot != null)
                {
                    var timeUntilStart = StartTime > now ? StartTime - now : TimeSpan.Zero;
                    var outcome = PolicySnapshot.Calculate(rentAndFees, depositTotal, timeUntilStart);
                    penalty = outcome.PenaltyAmount;
                    refundable = outcome.RefundableAmount;
                }
                else
                {
                    penalty = rentAndFees;
                    refundable = depositTotal;
                }
            }
            else
            {
                penalty = Money.Zero(Currency);
                refundable = rentAndFees.Add(depositTotal);
            }
        }

        var trimmedReason = reason.Trim();
        var formattedReason = string.IsNullOrWhiteSpace(normalizedParty)
            ? trimmedReason
            : $"{trimmedReason} (PenaltyParty: {normalizedParty})";

        Status = BookingStatus.Cancelled;
        UpdatedAt = now;

        _statusHistory.Add(new BookingStatusHistory(Guid.CreateVersion7(), Id, BookingStatus.Cancelled, now, $"Admin cancel: {formattedReason}"));
        return new CancellationOutcome(totalPaid, penalty, refundable, formattedReason);
    }

    public Result<string> Expire(DateTimeOffset now, string? reason = null)
    {
        if (Status != BookingStatus.Pending && Status != BookingStatus.Confirmed)
            return BookingsErrors.InvalidState($"{nameof(BookingStatus.Pending)} or {nameof(BookingStatus.Confirmed)}", Status);

        if (!IsExpiredAt(now))
            return BookingsErrors.NotYetExpired;

        var effectiveReason = string.IsNullOrWhiteSpace(reason)
            ? Status == BookingStatus.Pending
                ? "Booking request expired (12h owner approval timeout)"
                : "Payment deadline expired (2h payment timeout)"
            : reason.Trim();

        Status = BookingStatus.Expired;
        UpdatedAt = now;

        _statusHistory.Add(new BookingStatusHistory(Guid.CreateVersion7(), Id, BookingStatus.Expired, now, effectiveReason));
        return effectiveReason;
    }

    public Result StartTrip(DateTimeOffset now)
    {
        if (Status != BookingStatus.Paid)
            return BookingsErrors.InvalidState(nameof(BookingStatus.Paid), Status);

        if (now < StartTime.Subtract(PickupEarlyGraceWindow))
            return BookingsErrors.PickupTooEarly;

        if (now >= EndTime)
            return BookingsErrors.BookingWindowExpired;

        Status = BookingStatus.InProgress;
        UpdatedAt = now;

        _statusHistory.Add(new BookingStatusHistory(Guid.CreateVersion7(), Id, BookingStatus.InProgress, now, "Trip started"));
        return Result.Success();
    }

    public Result CompleteTrip(DateTimeOffset now, decimal? overKmFee = null, string? currency = null, decimal? lateReturnFee = null)
    {
        if (Status != BookingStatus.InProgress)
            return BookingsErrors.InvalidState(nameof(BookingStatus.InProgress), Status);

        if (overKmFee is < 0m || lateReturnFee is < 0m)
            return BookingsErrors.InvalidFee;

        var effectiveCurrency = string.IsNullOrWhiteSpace(currency) ? Currency : currency;

        Status = BookingStatus.Completed;
        UpdatedAt = now;

        _statusHistory.Add(new BookingStatusHistory(Guid.CreateVersion7(), Id, BookingStatus.Completed, now, "Trip completed"));

        if (overKmFee is > 0m)
        {
            var roundedFee = (long)Math.Round(overKmFee.Value, MidpointRounding.AwayFromZero);
            if (roundedFee > 0)
            {
                _lineItems.Add(new BookingLineItem(
                    Guid.CreateVersion7(),
                    Id,
                    BookingLineItemType.OverKmFee,
                    Money.Of(roundedFee, effectiveCurrency)));
            }
        }

        if (lateReturnFee is > 0m)
        {
            var roundedLateFee = (long)Math.Round(lateReturnFee.Value, MidpointRounding.AwayFromZero);
            if (roundedLateFee > 0)
            {
                _lineItems.Add(new BookingLineItem(
                    Guid.CreateVersion7(),
                    Id,
                    BookingLineItemType.LateReturnFee,
                    Money.Of(roundedLateFee, effectiveCurrency)));
            }
        }

        return Result.Success();
    }

    public Result AddOverKmFee(Money amount)
    {
        if (Status != BookingStatus.Completed)
            return BookingsErrors.OverKmFeeRequiresCompleted;

        if (amount == null || amount.Amount <= 0)
            return BookingsErrors.InvalidFee;

        _lineItems.Add(new BookingLineItem(Guid.CreateVersion7(), Id, BookingLineItemType.OverKmFee, amount));
        return Result.Success();
    }

    private Money SumLineItems(BookingLineItemType type) =>
        _lineItems
            .Where(l => l.Type == type)
            .Aggregate(Money.Zero(Currency), (acc, item) => acc.Add(item.Amount));

    private static bool IsTerminalState(BookingStatus status) =>
        status is BookingStatus.Completed or BookingStatus.Cancelled or BookingStatus.Rejected or BookingStatus.Expired;
}
