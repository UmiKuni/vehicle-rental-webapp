using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Messaging;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Availability.Contracts;
using CarRental.Modules.Bookings.Contracts;
using CarRental.Modules.Bookings.Contracts.Dtos;
using CarRental.Modules.Bookings.Contracts.Enums;
using CarRental.Modules.Bookings.Contracts.Events;
using CarRental.Modules.Bookings.Data;
using CarRental.Modules.Bookings.Data.Repositories;
using CarRental.Modules.Bookings.Entities;
using CarRental.Modules.Bookings.Errors;
using CarRental.Modules.Fleet.Contracts;
using CarRental.Modules.Fleet.Contracts.Dtos;
using CarRental.Modules.Pricing.Contracts;
using CarRental.Modules.Pricing.Contracts.Dtos;
using CarRental.Modules.Users.Contracts;
using CarRental.Modules.Users.Contracts.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CarRental.Modules.Bookings.Services;

internal sealed class BookingApiService : IBookingApi
{
    private readonly BookingDbContext _dbContext;
    private readonly IBookingRepository _repository;
    private readonly IUsersApi _usersApi;
    private readonly IFleetApi _fleetApi;
    private readonly IPricingApi _pricingApi;
    private readonly IAvailabilityApi _availabilityApi;
    private readonly IEventOutbox _eventOutbox;
    private readonly TimeProvider _clock;
    private readonly ILogger<BookingApiService> _logger;

    public BookingApiService(
        BookingDbContext dbContext,
        IBookingRepository repository,
        IUsersApi usersApi,
        IFleetApi fleetApi,
        IPricingApi pricingApi,
        IAvailabilityApi availabilityApi,
        IEventOutbox eventOutbox,
        TimeProvider clock,
        ILogger<BookingApiService>? logger = null)
    {
        _dbContext = dbContext;
        _repository = repository;
        _usersApi = usersApi;
        _fleetApi = fleetApi;
        _pricingApi = pricingApi;
        _availabilityApi = availabilityApi;
        _eventOutbox = eventOutbox;
        _clock = clock;
        _logger = logger ?? NullLogger<BookingApiService>.Instance;
    }

    public async Task<Result<BookingDetailDto>> CreateAsync(
        Guid customerId,
        CreateBookingRequest request,
        CancellationToken ct = default)
    {
        if (request is null)
            return BookingsErrors.InvalidVehicle;

        var inputValidation = Booking.ValidateCreateInput(customerId, request.VehicleId);
        if (inputValidation.IsFailure)
            return inputValidation.Error;

        if (!Booking.TryParseRentalPurpose(request.Purpose, out var purpose))
            return BookingsErrors.InvalidRentalPurpose;

        var periodResult = DateTimeRange.Create(request.StartTime, request.EndTime);
        if (periodResult.IsFailure)
            return BookingsErrors.InvalidDuration;

        var period = periodResult.Value;

        var prereqResult = await FetchCreatePrerequisitesAsync(customerId, request.VehicleId, period, ct);
        if (prereqResult.IsFailure)
            return prereqResult.Error;

        var (vehicle, quote) = prereqResult.Value;
        var cleaningFeeAmount = quote.Lines
            .Where(l => string.Equals(l.Type, nameof(BookingLineItemType.CleaningFee), StringComparison.OrdinalIgnoreCase))
            .Sum(l => l.Amount.Amount);
        var cleaningFee = cleaningFeeAmount > 0 ? Money.Of(cleaningFeeAmount, quote.Total.Currency) : null;
        var policyTiers = quote.Policy?.Tiers?.Select(t => new CancellationRefundTierInput(t.HoursBeforeStart, t.RefundPercent));
        var now = _clock.GetUtcNow();

        var bookingResult = Booking.Request(
            customerId,
            vehicle.OwnerId,
            request.VehicleId,
            period,
            request.PickupLocation,
            quote.Total,
            cleaningFee,
            quote.DepositAmount,
            policyTiers,
            now,
            purpose: purpose,
            purposeNote: request.PurposeNote,
            kmLimitPerDay: quote.KmLimitPerDay,
            overKmFeePerKm: quote.OverKmFeePerKm);

        if (bookingResult.IsFailure)
            return bookingResult.Error;

        var booking = bookingResult.Value;
        var bookingRequestedEvent = new BookingRequested(
            Guid.CreateVersion7(),
            now,
            booking.Id.Value,
            booking.CustomerId,
            booking.OwnerId,
            booking.VehicleId,
            period,
            quote.Total,
            quote.DepositAmount);

        var persistResult = await PlaceHoldAndSaveAsync(booking, period, bookingRequestedEvent, ct);
        if (persistResult.IsFailure)
            return persistResult.Error;

        return await MapToDetailDtoAsync(booking, vehicle, ct);
    }

    public Task<Result<PagedResult<BookingSummaryDto>>> GetMyBookingsAsync(
        Guid customerId,
        string? status = null,
        int page = 1,
        int pageSize = 10,
        CancellationToken ct = default) =>
        BuildPagedBookingsAsync(
            status,
            page,
            pageSize,
            (parsedStatus, normalizedPage, normalizedPageSize, token) =>
                _repository.GetPagedByCustomerAsync(customerId, parsedStatus, normalizedPage, normalizedPageSize, token),
            ct);

    public Task<Result<PagedResult<BookingSummaryDto>>> GetOwnerBookingsAsync(
        Guid ownerId,
        string? status = null,
        int page = 1,
        int pageSize = 10,
        CancellationToken ct = default) =>
        BuildPagedBookingsAsync(
            status,
            page,
            pageSize,
            (parsedStatus, normalizedPage, normalizedPageSize, token) =>
                _repository.GetPagedByOwnerAsync(ownerId, parsedStatus, normalizedPage, normalizedPageSize, token),
            ct);

    public async Task<Result<BookingDetailDto>> GetByIdAsync(
        Guid bookingId,
        Guid actorId,
        bool isAdmin = false,
        CancellationToken ct = default)
    {
        var bookingResult = await GetBookingOrFailAsync(bookingId, readOnly: true, ct);
        if (bookingResult.IsFailure)
            return bookingResult.Error;

        var booking = bookingResult.Value;
        var authResult = booking.EnsureCanView(actorId, isAdmin);
        if (authResult.IsFailure)
            return authResult.Error;

        return await MapToDetailDtoAsync(booking, null, ct);
    }

    public async Task<Result<BookingDetailDto>> ApproveAsync(
        Guid bookingId,
        Guid ownerId,
        CancellationToken ct = default)
    {
        var bookingResult = await GetBookingOrFailAsync(bookingId, readOnly: false, ct);
        if (bookingResult.IsFailure)
            return bookingResult.Error;

        var booking = bookingResult.Value;
        var now = _clock.GetUtcNow();
        var originalHoldExpiresAt = booking.CreatedAt.Add(Booking.PendingHoldDuration);
        var approveResult = booking.Approve(ownerId, now);
        if (approveResult.IsFailure)
            return approveResult.Error;

        var extendHoldResult = await _availabilityApi.ExtendHoldAsync(
            booking.VehicleId,
            booking.Id.Value,
            booking.PaymentDeadline!.Value,
            asOf: now,
            ct);
        if (extendHoldResult.IsFailure)
            return extendHoldResult.Error;

        var payableAmount = booking.GetPayableAmount();
        var depositPortion = booking.GetDepositAmount();
        var bookingConfirmedEvent = new BookingConfirmed(
            Guid.CreateVersion7(),
            now,
            booking.Id.Value,
            payableAmount,
            depositPortion,
            booking.PaymentDeadline!.Value);

        Result saveResult;
        try
        {
            saveResult = await SaveBookingChangesAndPublishAsync(booking.Id.Value, bookingConfirmedEvent, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Unexpected exception saving approved Booking {BookingId}; attempting hold restoration.",
                booking.Id.Value);
            await TryRestorePendingHoldAsync(booking.VehicleId, booking.Id.Value, originalHoldExpiresAt);
            throw;
        }

        if (saveResult.IsFailure)
        {
            await TryRestorePendingHoldAsync(booking.VehicleId, booking.Id.Value, originalHoldExpiresAt);
            return saveResult.Error;
        }

        return await MapToDetailDtoAsync(booking, null, ct);
    }

    public async Task<Result<BookingDetailDto>> RejectAsync(
        Guid bookingId,
        Guid ownerId,
        string reason,
        CancellationToken ct = default)
    {
        var bookingResult = await GetBookingOrFailAsync(bookingId, readOnly: false, ct);
        if (bookingResult.IsFailure)
            return bookingResult.Error;

        var booking = bookingResult.Value;
        var now = _clock.GetUtcNow();
        var trimmedReason = reason?.Trim() ?? string.Empty;

        var rejectResult = booking.Reject(ownerId, trimmedReason, now);
        if (rejectResult.IsFailure)
            return rejectResult.Error;

        var bookingRejectedEvent = new BookingRejected(
            Guid.CreateVersion7(),
            now,
            booking.Id.Value,
            ownerId,
            trimmedReason);

        var saveResult = await SaveBookingChangesAndPublishAsync(booking.Id.Value, bookingRejectedEvent, ct);
        if (saveResult.IsFailure)
            return saveResult.Error;

        await _availabilityApi.ReleaseHoldAsync(booking.VehicleId, booking.Id.Value, ct);

        return await MapToDetailDtoAsync(booking, null, ct);
    }

    public async Task<Result<BookingCancellationResultDto>> CancelAsync(
        Guid bookingId,
        Guid customerId,
        string reason,
        CancellationToken ct = default)
    {
        var bookingResult = await GetBookingOrFailAsync(bookingId, readOnly: false, ct);
        if (bookingResult.IsFailure)
            return bookingResult.Error;

        var booking = bookingResult.Value;
        var now = _clock.GetUtcNow();

        var cancelResult = booking.Cancel(customerId, reason, now);
        if (cancelResult.IsFailure)
            return cancelResult.Error;

        var outcome = cancelResult.Value;

        var bookingCancelledEvent = new BookingCancelled(
            Guid.CreateVersion7(),
            now,
            booking.Id.Value,
            booking.CustomerId,
            outcome.PenaltyAmount,
            outcome.RefundableAmount,
            outcome.EffectiveReason,
            cancelledBy: "Customer",
            ownerId: booking.OwnerId,
            penaltyParty: "Customer");

        var saveResult = await SaveBookingChangesAndPublishAsync(booking.Id.Value, bookingCancelledEvent, ct);
        if (saveResult.IsFailure)
            return saveResult.Error;

        await _availabilityApi.ReleaseHoldAsync(booking.VehicleId, booking.Id.Value, ct);

        return new BookingCancellationResultDto(
            booking.Id.Value,
            booking.Status.ToString(),
            outcome.TotalPaid.Amount,
            outcome.PenaltyAmount.Amount,
            outcome.RefundableAmount.Amount,
            outcome.EffectiveReason,
            now);
    }

    public async Task<Result<BookingCancellationResultDto>> OwnerCancelAsync(
        Guid bookingId,
        Guid ownerId,
        string reason,
        CancellationToken ct = default)
    {
        var bookingResult = await GetBookingOrFailAsync(bookingId, readOnly: false, ct);
        if (bookingResult.IsFailure)
            return bookingResult.Error;

        var booking = bookingResult.Value;
        var now = _clock.GetUtcNow();

        var cancelResult = booking.OwnerCancel(ownerId, reason, now);
        if (cancelResult.IsFailure)
            return cancelResult.Error;

        var outcome = cancelResult.Value;

        var bookingCancelledEvent = new BookingCancelled(
            Guid.CreateVersion7(),
            now,
            booking.Id.Value,
            booking.CustomerId,
            outcome.PenaltyAmount,
            outcome.RefundableAmount,
            outcome.EffectiveReason,
            cancelledBy: "Owner",
            ownerId: booking.OwnerId,
            penaltyParty: "Owner");

        var saveResult = await SaveBookingChangesAndPublishAsync(booking.Id.Value, bookingCancelledEvent, ct);
        if (saveResult.IsFailure)
            return saveResult.Error;

        await _availabilityApi.ReleaseHoldAsync(booking.VehicleId, booking.Id.Value, ct);

        return new BookingCancellationResultDto(
            booking.Id.Value,
            booking.Status.ToString(),
            outcome.TotalPaid.Amount,
            outcome.PenaltyAmount.Amount,
            outcome.RefundableAmount.Amount,
            outcome.EffectiveReason,
            now);
    }

    public async Task<Result<BookingCancellationResultDto>> AdminCancelAsync(
        Guid bookingId,
        Guid adminId,
        string reason,
        string penaltyParty,
        CancellationToken ct = default)
    {
        var bookingResult = await GetBookingOrFailAsync(bookingId, readOnly: false, ct);
        if (bookingResult.IsFailure)
            return bookingResult.Error;

        var booking = bookingResult.Value;
        var now = _clock.GetUtcNow();

        var cancelResult = booking.AdminCancel(adminId, reason, now, penaltyParty);
        if (cancelResult.IsFailure)
            return cancelResult.Error;

        var outcome = cancelResult.Value;

        var bookingCancelledEvent = new BookingCancelled(
            Guid.CreateVersion7(),
            now,
            booking.Id.Value,
            booking.CustomerId,
            outcome.PenaltyAmount,
            outcome.RefundableAmount,
            outcome.EffectiveReason,
            cancelledBy: "Admin",
            ownerId: booking.OwnerId,
            penaltyParty: string.IsNullOrWhiteSpace(penaltyParty) ? "None" : penaltyParty.Trim());

        var saveResult = await SaveBookingChangesAndPublishAsync(booking.Id.Value, bookingCancelledEvent, ct);
        if (saveResult.IsFailure)
            return saveResult.Error;

        await _availabilityApi.ReleaseHoldAsync(booking.VehicleId, booking.Id.Value, ct);

        return new BookingCancellationResultDto(
            booking.Id.Value,
            booking.Status.ToString(),
            outcome.TotalPaid.Amount,
            outcome.PenaltyAmount.Amount,
            outcome.RefundableAmount.Amount,
            outcome.EffectiveReason,
            now);
    }

    public async Task<bool> IsParticipantAsync(
        Guid bookingId,
        Guid userId,
        CancellationToken ct = default)
    {
        var bookingResult = await GetBookingOrFailAsync(bookingId, readOnly: true, ct);
        return bookingResult.IsSuccess && bookingResult.Value.IsParticipant(userId);
    }

    public async Task<Result> MarkPaidAsync(
        Guid bookingId,
        Guid paymentId,
        DateTimeOffset paidAt,
        CancellationToken ct = default)
    {
        var bookingResult = await GetBookingOrFailAsync(bookingId, readOnly: false, ct);
        if (bookingResult.IsFailure)
            return bookingResult.Error;

        var booking = bookingResult.Value;
        var markPaidResult = booking.MarkPaid(paymentId, paidAt);
        if (markPaidResult.IsFailure)
            return markPaidResult;

        var confirmHoldResult = await _availabilityApi.ConfirmHoldAsync(booking.VehicleId, booking.Id.Value, asOf: paidAt, ct);
        if (confirmHoldResult.IsFailure)
            return confirmHoldResult;

        var bookingPaidEvent = new BookingPaid(
            Guid.CreateVersion7(),
            paidAt,
            booking.Id.Value,
            booking.CustomerId,
            booking.OwnerId,
            booking.VehicleId,
            new DateTimeRange(booking.StartTime, booking.EndTime));

        var saveResult = await SaveBookingChangesAndPublishAsync(booking.Id.Value, bookingPaidEvent, ct);
        if (saveResult.IsFailure)
        {
            _repository.ClearChangeTracker();
            var reloadedResult = await GetBookingOrFailAsync(bookingId, readOnly: true, ct);
            if (reloadedResult.IsSuccess)
            {
                var reloaded = reloadedResult.Value;
                if (reloaded.Status == BookingStatus.Paid && reloaded.GetPaidPaymentId() == paymentId)
                    return Result.Success();

                if (reloaded.Status is BookingStatus.Cancelled or BookingStatus.Rejected or BookingStatus.Expired)
                {
                    var compensateResult = await _availabilityApi.ReleaseHoldAsync(
                        booking.VehicleId,
                        booking.Id.Value,
                        CancellationToken.None);
                    if (compensateResult.IsFailure)
                    {
                        _logger.LogWarning(
                            "Failed to release stranded availability booking for terminal Booking {BookingId} ({Status}): {ErrorCode} {ErrorMessage}",
                            booking.Id.Value,
                            reloaded.Status,
                            compensateResult.Error.Code,
                            compensateResult.Error.Message);
                    }
                }
            }

            return saveResult;
        }

        return Result.Success();
    }

    public async Task<Result<BookingRentalDetailsDto>> GetRentalDetailsAsync(
        Guid bookingId,
        CancellationToken ct = default)
    {
        var bookingResult = await GetBookingOrFailAsync(bookingId, readOnly: true, ct);
        if (bookingResult.IsFailure)
            return bookingResult.Error;

        var booking = bookingResult.Value;
        var totalRentAmount = booking.GetTotalRentAmount().Amount;
        var depositAmount = booking.GetDepositAmount().Amount;
        var vehicleResult = await _fleetApi.GetVehicleSummaryAsync(booking.VehicleId, ct);
        var vehicleType = vehicleResult.IsSuccess ? vehicleResult.Value.VehicleType : "Car";

        return new BookingRentalDetailsDto(
            booking.Id.Value,
            booking.CustomerId,
            booking.OwnerId,
            booking.VehicleId,
            booking.Status.ToString(),
            booking.StartTime,
            booking.EndTime,
            totalRentAmount,
            depositAmount,
            booking.Purpose.ToString(),
            booking.PurposeNote,
            vehicleType,
            booking.PaymentDeadline,
            booking.GetPaidPaymentId(),
            booking.KmLimitPerDay,
            booking.OverKmFeePerKm?.Amount);
    }

    private async Task TryRestorePendingHoldAsync(Guid vehicleId, Guid bookingId, DateTimeOffset originalHoldExpiresAt)
    {
        if (originalHoldExpiresAt <= _clock.GetUtcNow())
            return;

        try
        {
            var restoreResult = await _availabilityApi.ExtendHoldAsync(
                vehicleId,
                bookingId,
                originalHoldExpiresAt,
                CancellationToken.None);

            if (restoreResult.IsFailure)
            {
                _logger.LogWarning(
                    "Failed to restore original pending hold expiry for Booking {BookingId} on Vehicle {VehicleId}: {ErrorCode} {ErrorMessage}",
                    bookingId,
                    vehicleId,
                    restoreResult.Error.Code,
                    restoreResult.Error.Message);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Exception while restoring original pending hold expiry for Booking {BookingId} on Vehicle {VehicleId}.",
                bookingId,
                vehicleId);
        }
    }

    public async Task<Result> StartTripAsync(
        Guid bookingId,
        DateTimeOffset startedAt,
        CancellationToken ct = default)
    {
        var bookingResult = await GetBookingOrFailAsync(bookingId, readOnly: false, ct);
        if (bookingResult.IsFailure)
            return bookingResult.Error;

        var startResult = bookingResult.Value.StartTrip(startedAt);
        if (startResult.IsFailure)
            return startResult;

        return await SaveBookingChangesAsync(bookingResult.Value.Id.Value, ct);
    }

    public Task<Result> CompleteTripAsync(
        Guid bookingId,
        decimal? overKmFee,
        DateTimeOffset completedAt,
        CancellationToken ct = default) =>
        CompleteTripAsync(bookingId, overKmFee, lateReturnFee: null, completedAt, ct);

    public async Task<Result> CompleteTripAsync(
        Guid bookingId,
        decimal? overKmFee,
        decimal? lateReturnFee,
        DateTimeOffset completedAt,
        CancellationToken ct = default)
    {
        var bookingResult = await GetBookingOrFailAsync(bookingId, readOnly: false, ct);
        if (bookingResult.IsFailure)
            return bookingResult.Error;

        var booking = bookingResult.Value;
        var completeResult = booking.CompleteTrip(completedAt, overKmFee, lateReturnFee: lateReturnFee);
        if (completeResult.IsFailure)
            return completeResult;

        var bookingCompletedEvent = new BookingCompleted(
            Guid.CreateVersion7(),
            completedAt,
            booking.Id.Value,
            booking.VehicleId,
            booking.CustomerId,
            booking.OwnerId);

        return await SaveBookingChangesAndPublishAsync(booking.Id.Value, bookingCompletedEvent, ct);
    }

    private async Task<Result<(VehicleSummaryDto Vehicle, QuoteDto Quote)>> FetchCreatePrerequisitesAsync(
        Guid customerId,
        Guid vehicleId,
        DateTimeRange period,
        CancellationToken ct)
    {
        var eligibilityResult = await _usersApi.GetBookingEligibilityAsync(customerId, ct);
        if (eligibilityResult.IsFailure)
            return eligibilityResult.Error;

        if (!eligibilityResult.Value.IsEligible)
            return BookingsErrors.CustomerNotEligible(eligibilityResult.Value.IneligibilityReason ?? string.Empty);

        var vehicleResult = await _fleetApi.GetVehicleSummaryAsync(vehicleId, ct);
        if (vehicleResult.IsFailure)
            return vehicleResult.Error;

        var vehicle = vehicleResult.Value;
        if (!string.Equals(vehicle.Status, "Published", StringComparison.OrdinalIgnoreCase))
            return BookingsErrors.VehicleNotPublished;

        if (eligibilityResult.Value.VerifiedLicenseClasses is { } verifiedClasses &&
            !IsLicenseCompatible(vehicle.VehicleType, verifiedClasses))
        {
            return BookingsErrors.IncompatibleDriverLicense(vehicle.VehicleType);
        }

        var quoteResult = await _pricingApi.GetQuoteAsync(vehicleId, period, ct);
        if (quoteResult.IsFailure)
            return quoteResult.Error;

        return (vehicle, quoteResult.Value);
    }

    private async Task<Result> PlaceHoldAndSaveAsync(
        Booking booking,
        DateTimeRange period,
        BookingRequested bookingRequestedEvent,
        CancellationToken ct)
    {
        var holdResult = await _availabilityApi.PlaceHoldAsync(
            booking.VehicleId,
            booking.Id.Value,
            period,
            Booking.PendingHoldDuration,
            ct);

        if (holdResult.IsFailure)
            return holdResult.Error;

        _repository.Add(booking);
        try
        {
            await _eventOutbox.SaveChangesAndPublishAsync(_dbContext, bookingRequestedEvent, ct);
        }
        catch
        {
            try
            {
                await _availabilityApi.ReleaseHoldAsync(booking.VehicleId, booking.Id.Value, CancellationToken.None);
            }
            catch (Exception releaseEx)
            {
                _logger.LogError(
                    releaseEx,
                    "Failed to release availability hold for Vehicle {VehicleId}, Booking {BookingId} after booking save failure.",
                    booking.VehicleId,
                    booking.Id.Value);
            }

            throw;
        }

        return Result.Success();
    }

    private async Task<Result> SaveBookingChangesAsync(Guid bookingId, CancellationToken ct)
    {
        try
        {
            await _dbContext.SaveChangesAsync(ct);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException ex)
        {
            _logger.LogWarning(ex, "Optimistic concurrency conflict while updating Booking {BookingId}.", bookingId);
            return BookingsErrors.ConcurrentModification;
        }
    }

    private async Task<Result> SaveBookingChangesAndPublishAsync<TEvent>(
        Guid bookingId,
        TEvent integrationEvent,
        CancellationToken ct)
        where TEvent : class, IIntegrationEvent
    {
        try
        {
            await _eventOutbox.SaveChangesAndPublishAsync(_dbContext, integrationEvent, ct);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException ex)
        {
            _logger.LogWarning(ex, "Optimistic concurrency conflict while updating Booking {BookingId}.", bookingId);
            return BookingsErrors.ConcurrentModification;
        }
    }

    private async Task<Result<PagedResult<BookingSummaryDto>>> BuildPagedBookingsAsync(
        string? status,
        int page,
        int pageSize,
        Func<BookingStatus?, int, int, CancellationToken, Task<(IReadOnlyList<Booking> Items, int TotalCount)>> fetchPage,
        CancellationToken ct)
    {
        if (!TryParseStatus(status, out var parsedStatus))
            return BookingsErrors.InvalidStatusFilter;

        var normalizedPage = Math.Max(1, page);
        var normalizedPageSize = Math.Clamp(pageSize, 1, 100);

        var (items, totalCount) = await fetchPage(parsedStatus, normalizedPage, normalizedPageSize, ct);
        var summaries = await MapToSummaryDtosAsync(items, ct);

        return new PagedResult<BookingSummaryDto>(
            summaries,
            totalCount,
            normalizedPage,
            normalizedPageSize);
    }

    private async Task<Result<Booking>> GetBookingOrFailAsync(
        Guid bookingId,
        bool readOnly,
        CancellationToken ct)
    {
        if (bookingId == Guid.Empty)
            return BookingsErrors.NotFound;

        var id = BookingId.From(bookingId);
        var booking = readOnly
            ? await _repository.GetByIdReadOnlyAsync(id, ct)
            : await _repository.GetByIdAsync(id, ct);

        return booking is not null ? booking : BookingsErrors.NotFound;
    }

    private async Task<IReadOnlyList<BookingSummaryDto>> MapToSummaryDtosAsync(
        IReadOnlyList<Booking> bookings,
        CancellationToken ct)
    {
        var vehicleCache = new Dictionary<Guid, VehicleSummaryDto?>();
        if (bookings.Count > 0)
        {
            var uniqueVehicleIds = bookings.Select(b => b.VehicleId).Distinct().ToList();
            var batchResult = await _fleetApi.GetVehicleSummariesAsync(uniqueVehicleIds, ct);
            if (batchResult is { IsSuccess: true, Value: not null })
            {
                foreach (var (id, dto) in batchResult.Value)
                {
                    vehicleCache[id] = dto;
                }
            }
        }

        var summaries = new List<BookingSummaryDto>(bookings.Count);

        foreach (var booking in bookings)
        {
            if (!vehicleCache.TryGetValue(booking.VehicleId, out var vehicle))
            {
                var vehicleResult = await _fleetApi.GetVehicleSummaryAsync(booking.VehicleId, ct);
                vehicle = vehicleResult is { IsSuccess: true } ? vehicleResult.Value : null;
                vehicleCache[booking.VehicleId] = vehicle;
            }

            var totalRentAmount = booking.GetTotalRentAmount().Amount;

            summaries.Add(new BookingSummaryDto(
                booking.Id.Value,
                booking.VehicleId,
                FormatVehicleModel(vehicle),
                vehicle?.PlateNumber ?? string.Empty,
                booking.StartTime,
                booking.EndTime,
                booking.Status.ToString(),
                totalRentAmount,
                booking.CreatedAt,
                booking.Purpose.ToString(),
                booking.PurposeNote,
                vehicle?.VehicleType ?? "Car"));
        }

        return summaries;
    }

    private async Task<BookingDetailDto> MapToDetailDtoAsync(
        Booking booking,
        VehicleSummaryDto? knownVehicle,
        CancellationToken ct)
    {
        var vehicle = knownVehicle;
        if (vehicle is null)
        {
            var vehicleResult = await _fleetApi.GetVehicleSummaryAsync(booking.VehicleId, ct);
            if (vehicleResult.IsSuccess)
                vehicle = vehicleResult.Value;
        }

        var contactResult = await _usersApi.GetContactAsync(booking.CustomerId, ct);
        var customerName = contactResult.IsSuccess ? contactResult.Value.FullName : string.Empty;
        var customerPhone = contactResult.IsSuccess ? contactResult.Value.Phone : string.Empty;

        var totalRentAmount = booking.GetTotalRentAmount().Amount;
        var securityDepositAmount = booking.GetDepositAmount().Amount;
        var holdExpiresAt = booking.GetHoldExpiresAt();

        var lineItems = booking.LineItems
            .Select(l => new BookingLineItemDto(
                l.Id,
                l.Type.ToString(),
                l.Amount.Amount,
                GetLineItemDescription(l.Type)))
            .ToList();

        var histories = booking.StatusHistory
            .OrderBy(h => h.ChangedAt)
            .Select(h => new BookingStatusHistoryDto(
                h.Status.ToString(),
                h.ChangedAt,
                h.Reason))
            .ToList();

        return new BookingDetailDto(
            booking.Id.Value,
            booking.CustomerId,
            customerName,
            customerPhone,
            booking.OwnerId,
            booking.VehicleId,
            vehicle?.PlateNumber ?? string.Empty,
            FormatVehicleModel(vehicle),
            booking.Status.ToString(),
            booking.StartTime,
            booking.EndTime,
            booking.PickupLocation,
            totalRentAmount,
            securityDepositAmount,
            holdExpiresAt,
            booking.CreatedAt,
            lineItems,
            histories,
            booking.Purpose.ToString(),
            booking.PurposeNote,
            vehicle?.VehicleType ?? "Car");
    }

    private static bool IsLicenseCompatible(string? vehicleType, IReadOnlyCollection<LicenseClass> verifiedClasses)
    {
        if (string.Equals(vehicleType, "Motorbike", StringComparison.OrdinalIgnoreCase))
        {
            return verifiedClasses.Any(c => c is LicenseClass.A1 or LicenseClass.A2 or LicenseClass.A or LicenseClass.IDP);
        }

        return verifiedClasses.Any(c => c is
            LicenseClass.B1 or
            LicenseClass.B2 or
            LicenseClass.B or
            LicenseClass.C or
            LicenseClass.D1 or
            LicenseClass.D2 or
            LicenseClass.D or
            LicenseClass.E or
            LicenseClass.FC or
            LicenseClass.IDP);
    }

    private static string FormatVehicleModel(VehicleSummaryDto? vehicle) =>
        vehicle is null
            ? string.Empty
            : $"{vehicle.BrandName} {vehicle.ModelName}".Trim();

    private static string GetLineItemDescription(BookingLineItemType type) => type switch
    {
        BookingLineItemType.Rent => "Vehicle rental charge",
        BookingLineItemType.Deposit => "Security deposit",
        BookingLineItemType.CleaningFee => "Cleaning fee",
        BookingLineItemType.OverKmFee => "Over-kilometre surcharge",
        _ => type.ToString()
    };

    private static bool TryParseStatus(string? status, out BookingStatus? parsedStatus)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            parsedStatus = null;
            return true;
        }

        if (Enum.TryParse<BookingStatus>(status.Trim(), ignoreCase: true, out var value)
            && Enum.IsDefined(value))
        {
            parsedStatus = value;
            return true;
        }

        parsedStatus = null;
        return false;
    }
}
