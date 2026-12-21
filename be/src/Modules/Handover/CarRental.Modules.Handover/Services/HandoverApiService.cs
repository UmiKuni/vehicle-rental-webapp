using CarRental.BuildingBlocks.Messaging;
using CarRental.BuildingBlocks.Results;
using CarRental.BuildingBlocks.Storage;
using CarRental.Modules.Bookings.Contracts;
using CarRental.Modules.Bookings.Contracts.Dtos;
using CarRental.Modules.Handover.Contracts;
using CarRental.Modules.Handover.Contracts.Dtos;
using CarRental.Modules.Handover.Contracts.Enums;
using CarRental.Modules.Handover.Contracts.Events;
using CarRental.Modules.Handover.Data;
using CarRental.Modules.Handover.Data.Repositories;
using CarRental.Modules.Handover.Entities;
using CarRental.Modules.Handover.Errors;
using CarRental.Modules.Payments.Contracts;
using CarRental.Modules.Pricing.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using HandoverEntity = CarRental.Modules.Handover.Entities.Handover;

namespace CarRental.Modules.Handover.Services;

internal sealed class HandoverApiService : IHandoverApi
{
    private readonly HandoverDbContext _dbContext;
    private readonly IHandoverRepository _repository;
    private readonly IBookingApi _bookingApi;
    private readonly IPricingApi _pricingApi;
    private readonly IEventOutbox _eventOutbox;
    private readonly TimeProvider _clock;
    private readonly IImageStorage _imageStorage;
    private readonly IPaymentsApi? _paymentsApi;
    private readonly ILogger<HandoverApiService> _logger;

    public HandoverApiService(
        HandoverDbContext dbContext,
        IHandoverRepository repository,
        IBookingApi bookingApi,
        IPricingApi pricingApi,
        IEventOutbox eventOutbox,
        TimeProvider clock,
        IImageStorage? imageStorage = null,
        IPaymentsApi? paymentsApi = null,
        ILogger<HandoverApiService>? logger = null)
    {
        _dbContext = dbContext;
        _repository = repository;
        _bookingApi = bookingApi;
        _pricingApi = pricingApi;
        _eventOutbox = eventOutbox;
        _clock = clock;
        _imageStorage = imageStorage ?? new InMemoryImageStorage(clock);
        _paymentsApi = paymentsApi;
        _logger = logger ?? NullLogger<HandoverApiService>.Instance;
    }

    public async Task<Result<HandoverDetailDto>> CreateAsync(
        Guid actorId,
        CreateHandoverRequest request,
        CancellationToken ct = default)
    {
        if (!TryParseEnum(request.Type, out HandoverType type))
            return HandoverErrors.InvalidType;

        var detailsResult = await _bookingApi.GetRentalDetailsAsync(request.BookingId, ct);
        if (detailsResult.IsFailure)
            return detailsResult.Error;

        var details = detailsResult.Value;
        if (actorId != details.CustomerId && actorId != details.OwnerId)
            return HandoverErrors.NotParticipant;

        var existing = await _repository.GetByBookingAndTypeAsync(request.BookingId, type, ct);
        if (existing is not null)
            return HandoverErrors.AlreadyExistsForType;

        var existingContext = await _repository.GetContextAsync(details.BookingId, ct);
        var context = existingContext ?? new HandoverContext(
            details.BookingId,
            details.VehicleId,
            details.CustomerId,
            details.OwnerId,
            details.StartTime,
            details.EndTime,
            details.KmLimitPerDay,
            details.OverKmFeePerKm);

        var startResult = HandoverEntity.Start(context, type, details.Status, actorId, _clock.GetUtcNow());
        if (startResult.IsFailure)
            return startResult.Error;

        if (existingContext is null)
            _repository.AddContext(context);

        var handover = startResult.Value;
        _repository.Add(handover);

        try
        {
            await _dbContext.SaveChangesAsync(ct);
            return ToDetailDto(handover);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            return HandoverErrors.AlreadyExistsForType;
        }
    }

    public async Task<Result<IReadOnlyList<HandoverSummaryDto>>> GetByBookingAsync(
        Guid bookingId,
        Guid actorId,
        bool isAdmin = false,
        CancellationToken ct = default)
    {
        var authResult = await EnsureParticipantAsync(bookingId, actorId, isAdmin, ct);
        if (authResult.IsFailure)
            return authResult.Error;

        var handovers = await _repository.GetByBookingIdAsync(bookingId, ct);
        return Result.Success<IReadOnlyList<HandoverSummaryDto>>(
            handovers.Select(ToSummaryDto).ToList());
    }

    public async Task<Result<HandoverDetailDto>> GetByIdAsync(
        Guid handoverId,
        Guid actorId,
        bool isAdmin = false,
        CancellationToken ct = default)
    {
        var handoverResult = await GetHandoverOrFailAsync(handoverId, ct);
        if (handoverResult.IsFailure)
            return handoverResult.Error;

        var handover = handoverResult.Value;
        var authResult = await EnsureParticipantAsync(handover.BookingId, actorId, isAdmin, ct);
        if (authResult.IsFailure)
            return authResult.Error;

        return ToDetailDto(handover);
    }

    public async Task<Result<VehicleConditionDto>> UpdateConditionAsync(
        Guid handoverId,
        Guid actorId,
        UpdateVehicleConditionRequest request,
        CancellationToken ct = default)
    {
        var handoverResult = await GetHandoverOrFailAsync(handoverId, ct);
        if (handoverResult.IsFailure)
            return handoverResult.Error;

        var handover = handoverResult.Value;
        var authResult = await EnsureParticipantAsync(handover.BookingId, actorId, isAdmin: false, ct);
        if (authResult.IsFailure)
            return authResult.Error;

        if (handover.Type == HandoverType.Return)
        {
            var pickup = await _repository.GetByBookingAndTypeAsync(handover.BookingId, HandoverType.Pickup, ct);
            if (pickup?.Condition is not null && request.Odo < pickup.Condition.Odometer)
                return HandoverErrors.OdometerDecreased(request.Odo, pickup.Condition.Odometer);
        }

        var result = handover.SetCondition(request.Odo, request.FuelLevel, request.DamageNote);
        if (result.IsFailure)
            return result.Error;

        await _dbContext.SaveChangesAsync(ct);
        return ToConditionDto(handover.Condition!);
    }

    public async Task<Result<HandoverPhotoDto>> AddPhotoAsync(
        Guid handoverId,
        Guid actorId,
        UploadHandoverPhotoRequest request,
        CancellationToken ct = default)
    {
        if (!TryParseEnum(request.Corner, out PhotoCorner corner))
            return HandoverErrors.InvalidCorner;

        var handoverResult = await GetHandoverOrFailAsync(handoverId, ct);
        if (handoverResult.IsFailure)
            return handoverResult.Error;

        var handover = handoverResult.Value;
        var authResult = await EnsureParticipantAsync(handover.BookingId, actorId, isAdmin: false, ct);
        if (authResult.IsFailure)
            return authResult.Error;

        var previousStorageKey = handover.Photos.FirstOrDefault(p => p.Corner == corner)?.StorageKey;

        var result = handover.AddPhoto(corner, request.StorageKey, request.FileHash, request.ClientCapturedAt, _clock.GetUtcNow());
        if (result.IsFailure)
            return result.Error;

        try
        {
            await _dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            _repository.ClearChangeTracker();
            return HandoverErrors.ConcurrentPhotoUpload;
        }
        catch (DbUpdateConcurrencyException)
        {
            _repository.ClearChangeTracker();
            return HandoverErrors.ConcurrentPhotoUpload;
        }

        var photo = handover.Photos.Single(p => p.Corner == corner);
        if (!string.IsNullOrWhiteSpace(previousStorageKey)
            && !string.Equals(previousStorageKey, photo.StorageKey, StringComparison.Ordinal))
        {
            _ = await _imageStorage.DeleteAsync(previousStorageKey, StorageVisibility.Private, CancellationToken.None);
        }

        return ToPhotoDto(photo);
    }

    public async Task<Result<HandoverPhotoDto>> UploadPhotoFileAsync(
        Guid handoverId,
        Guid actorId,
        UploadHandoverPhotoFileRequest request,
        CancellationToken ct = default)
    {
        if (!TryParseEnum(request.Corner, out PhotoCorner corner))
            return HandoverErrors.InvalidCorner;

        var handoverResult = await GetHandoverOrFailAsync(handoverId, ct);
        if (handoverResult.IsFailure)
            return handoverResult.Error;

        var handover = handoverResult.Value;
        var authResult = await EnsureParticipantAsync(handover.BookingId, actorId, isAdmin: false, ct);
        if (authResult.IsFailure)
            return authResult.Error;

        var mutableResult = handover.EnsureMutable();
        if (mutableResult.IsFailure)
            return mutableResult.Error;

        var previousStorageKey = handover.Photos.FirstOrDefault(p => p.Corner == corner)?.StorageKey;

        var uploadResult = await _imageStorage.UploadAsync(
            new UploadRequest(
                request.Content,
                request.FileName,
                request.ContentType,
                $"handover/{handover.BookingId:N}",
                StorageVisibility.Private),
            ct);
        if (uploadResult.IsFailure)
            return uploadResult.Error;

        var uploaded = uploadResult.Value;
        var capturedAt = request.ClientCapturedAt ?? _clock.GetUtcNow();
        var serverNow = _clock.GetUtcNow();
        var addResult = handover.AddPhoto(corner, uploaded.StorageKey, uploaded.FileHash, capturedAt, serverNow);
        if (addResult.IsFailure)
        {
            await _imageStorage.DeleteAsync(uploaded.StorageKey, StorageVisibility.Private, CancellationToken.None);
            return addResult.Error;
        }

        try
        {
            await _dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            _repository.ClearChangeTracker();
            _ = await _imageStorage.DeleteAsync(uploaded.StorageKey, StorageVisibility.Private, CancellationToken.None);
            return HandoverErrors.ConcurrentPhotoUpload;
        }
        catch (DbUpdateConcurrencyException)
        {
            _repository.ClearChangeTracker();
            _ = await _imageStorage.DeleteAsync(uploaded.StorageKey, StorageVisibility.Private, CancellationToken.None);
            return HandoverErrors.ConcurrentPhotoUpload;
        }
        catch
        {
            _repository.ClearChangeTracker();
            _ = await _imageStorage.DeleteAsync(uploaded.StorageKey, StorageVisibility.Private, CancellationToken.None);
            throw;
        }

        if (!string.IsNullOrWhiteSpace(previousStorageKey)
            && !string.Equals(previousStorageKey, uploaded.StorageKey, StringComparison.Ordinal))
        {
            _ = await _imageStorage.DeleteAsync(previousStorageKey, StorageVisibility.Private, CancellationToken.None);
        }

        var photo = handover.Photos.Single(p => p.Corner == corner);
        return ToPhotoDto(photo);
    }

    public async Task<Result<HandoverDetailDto>> ConfirmAsync(
        Guid handoverId,
        Guid actorId,
        ConfirmHandoverRequest request,
        CancellationToken ct = default)
    {
        if (!HandoverEntity.TryParseConfirmationRole(request.ConfirmedByRole, out var role))
            return HandoverErrors.InvalidRole;

        var handoverResult = await GetHandoverOrFailAsync(handoverId, ct);
        if (handoverResult.IsFailure)
            return handoverResult.Error;

        var handover = handoverResult.Value;
        var detailsResult = await _bookingApi.GetRentalDetailsAsync(handover.BookingId, ct);
        if (detailsResult.IsFailure)
            return detailsResult.Error;

        var details = detailsResult.Value;

        int? pickupOdometer = null;
        if (handover.Type == HandoverType.Return)
        {
            var pickup = await _repository.GetByBookingAndTypeAsync(handover.BookingId, HandoverType.Pickup, ct);
            pickupOdometer = pickup?.Condition?.Odometer;
        }

        var now = _clock.GetUtcNow();
        var confirmResult = handover.Confirm(actorId, role, details.CustomerId, details.OwnerId, now, pickupOdometer, request.SignatureToken);
        if (confirmResult.IsFailure)
            return confirmResult.Error;

        var eventsToPublish = new List<CarRental.BuildingBlocks.Messaging.IIntegrationEvent>();
        if (handover.Status == HandoverStatus.Confirmed)
        {
            var syncResult = await SyncBookingOnConfirmedAsync(handover, details, pickupOdometer, now, ct);
            if (syncResult.IsFailure)
                return syncResult.Error;

            var (distanceKm, lateEvent) = syncResult.Value;
            eventsToPublish.Add(new HandoverConfirmed(
                Guid.CreateVersion7(),
                now,
                handover.BookingId,
                handover.Type.ToString(),
                handover.Condition!.Odometer,
                handover.Condition.FuelLevel,
                now,
                distanceKm));

            if (lateEvent is not null)
                eventsToPublish.Add(lateEvent);
        }

        try
        {
            if (eventsToPublish.Count > 0)
            {
                await _eventOutbox.SaveChangesAndPublishRangeAsync(_dbContext, eventsToPublish, ct);
            }
            else
            {
                await _dbContext.SaveChangesAsync(ct);
            }
        }
        catch (DbUpdateConcurrencyException)
        {
            _repository.ClearChangeTracker();
            var reloaded = await _repository.GetByIdAsync(handover.Id, ct);
            if (reloaded is not null)
            {
                if (reloaded.Status == HandoverStatus.Confirmed
                    || (role == HandoverConfirmationRole.Customer && reloaded.ConfirmedByCustomerAt.HasValue)
                    || (role == HandoverConfirmationRole.Owner && reloaded.ConfirmedByOwnerAt.HasValue))
                {
                    return HandoverErrors.AlreadyConfirmed;
                }
            }

            return HandoverErrors.ConcurrentConfirmation;
        }

        return ToDetailDto(handover);
    }

    private async Task<Result<HandoverEntity>> GetHandoverOrFailAsync(Guid handoverId, CancellationToken ct)
    {
        if (handoverId == Guid.Empty)
            return HandoverErrors.NotFound;

        var handover = await _repository.GetByIdAsync(HandoverId.From(handoverId), ct);
        return handover is not null ? handover : HandoverErrors.NotFound;
    }

    private async Task<Result> EnsureParticipantAsync(
        Guid bookingId,
        Guid actorId,
        bool isAdmin,
        CancellationToken ct)
    {
        if (isAdmin || await _bookingApi.IsParticipantAsync(bookingId, actorId, ct))
            return Result.Success();

        return HandoverErrors.NotParticipant;
    }

    private async Task<Result<(int? DistanceKm, VehicleReturnedLate? LateEvent)>> SyncBookingOnConfirmedAsync(
        HandoverEntity handover,
        BookingRentalDetailsDto details,
        int? pickupOdometer,
        DateTimeOffset now,
        CancellationToken ct)
    {
        int? distanceKm = handover.CalculateDrivenDistanceKm(pickupOdometer);
        VehicleReturnedLate? lateEvent = null;

        if (handover.Type == HandoverType.Pickup)
        {
            var startResult = await _bookingApi.StartTripAsync(handover.BookingId, now, ct);
            if (startResult.IsFailure)
                return startResult.Error;
        }
        else if (handover.Type == HandoverType.Return)
        {
            var context = await _repository.GetContextAsync(handover.BookingId, ct)
                ?? new HandoverContext(
                    details.BookingId,
                    details.VehicleId,
                    details.CustomerId,
                    details.OwnerId,
                    details.StartTime,
                    details.EndTime,
                    details.KmLimitPerDay,
                    details.OverKmFeePerKm);

            var overKmFeeResult = await CalculateOverKmFeeAsync(
                handover,
                context,
                details,
                pickupOdometer,
                ct);
            if (overKmFeeResult.IsFailure)
                return overKmFeeResult.Error;

            var overKmFee = overKmFeeResult.Value;
            decimal? lateReturnFee = null;

            if (now > context.EndTime.AddMinutes(30))
            {
                var lateHours = (int)Math.Ceiling((now - context.EndTime).TotalHours);
                var dailyRate = details.TotalRentAmount / context.GetBillableDays();
                var computedLateFee = Math.Round(lateHours * (dailyRate / 24m), 0, MidpointRounding.AwayFromZero);
                if (computedLateFee > 0m)
                    lateReturnFee = computedLateFee;

                lateEvent = new VehicleReturnedLate(
                    Guid.CreateVersion7(),
                    now,
                    handover.BookingId,
                    context.VehicleId,
                    context.CustomerId,
                    context.OwnerId,
                    context.EndTime,
                    now,
                    lateHours,
                    lateReturnFee ?? 0m);
            }

            var completeResult = await _bookingApi.CompleteTripAsync(
                handover.BookingId,
                overKmFee > 0 ? overKmFee : null,
                lateReturnFee > 0 ? lateReturnFee : null,
                now,
                ct);
            if (completeResult.IsFailure)
                return completeResult.Error;

            var totalSurcharge = (overKmFee ?? 0m) + (lateReturnFee ?? 0m);
            if (totalSurcharge > 0m && _paymentsApi is not null)
            {
                try
                {
                    var surchargeReason = (overKmFee > 0m, lateReturnFee > 0m) switch
                    {
                        (true, true) => $"Over-km ({overKmFee:0} VND) and late return ({lateReturnFee:0} VND) surcharges",
                        (true, false) => $"Over-km surcharge ({overKmFee:0} VND)",
                        _ => $"Late return surcharge ({lateReturnFee:0} VND)"
                    };

                    var deductResult = await _paymentsApi.DeductDepositForBookingAsync(
                        handover.BookingId,
                        totalSurcharge,
                        surchargeReason,
                        ct);
                    if (deductResult.IsFailure)
                    {
                        _logger.LogWarning(
                            "Could not auto-deduct surcharge ({Surcharge}) from deposit for Booking {BookingId}: {ErrorCode} {ErrorMessage}",
                            totalSurcharge,
                            handover.BookingId,
                            deductResult.Error.Code,
                            deductResult.Error.Message);
                    }
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    _logger.LogWarning(
                        ex,
                        "Exception auto-deducting surcharge ({Surcharge}) from deposit for Booking {BookingId}.",
                        totalSurcharge,
                        handover.BookingId);
                }
            }
        }

        return Result<(int? DistanceKm, VehicleReturnedLate? LateEvent)>.Success((distanceKm, lateEvent));
    }

    private async Task<Result<decimal?>> CalculateOverKmFeeAsync(
        HandoverEntity handover,
        HandoverContext context,
        BookingRentalDetailsDto details,
        int? pickupOdometer,
        CancellationToken ct)
    {
        var kmLimit = context.KmLimitPerDay ?? details.KmLimitPerDay;
        var overKmRate = context.OverKmFeePerKm ?? details.OverKmFeePerKm;

        if (kmLimit.HasValue)
        {
            if (!overKmRate.HasValue || overKmRate.Value <= 0m)
                return Result<decimal?>.Success(null);

            return Result<decimal?>.Success(
                handover.CalculateOverKmFee(
                    context,
                    pickupOdometer,
                    kmLimit.Value,
                    overKmRate.Value));
        }

        var pricingResult = await _pricingApi.GetPricingAsync(context.VehicleId, ct);
        if (pricingResult.IsFailure)
        {
            if (string.Equals(pricingResult.Error.Code, "pricing.not_found", StringComparison.Ordinal))
                return Result<decimal?>.Success(null);

            return pricingResult.Error;
        }

        var pricing = pricingResult.Value;
        var overKmRule = pricing.FeeRules.FirstOrDefault(
            r => string.Equals(r.Type, "OverKm", StringComparison.OrdinalIgnoreCase));
        if (overKmRule is null)
            return Result<decimal?>.Success(null);

        return Result<decimal?>.Success(
            handover.CalculateOverKmFee(
                context,
                pickupOdometer,
                pricing.KmLimit,
                overKmRule.Amount.Amount));
    }

    private static bool TryParseEnum<TEnum>(string? value, out TEnum parsed)
        where TEnum : struct, Enum
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(value) || int.TryParse(value, out _))
            return false;

        return Enum.TryParse(value.Trim(), ignoreCase: true, out parsed) && Enum.IsDefined(parsed);
    }

    private HandoverDetailDto ToDetailDto(HandoverEntity handover) =>
        new(
            handover.Id.Value,
            handover.BookingId,
            handover.Type.ToString(),
            handover.Status.ToString(),
            handover.ServerReceivedAt,
            handover.Condition is null ? null : ToConditionDto(handover.Condition),
            handover.Photos
                .OrderBy(p => p.Corner)
                .Select(ToPhotoDto)
                .ToList(),
            handover.ConfirmedByOwnerAt.HasValue,
            handover.ConfirmedByCustomerAt.HasValue,
            handover.ConfirmedAt);

    private static HandoverSummaryDto ToSummaryDto(HandoverEntity handover) =>
        new(
            handover.Id.Value,
            handover.BookingId,
            handover.Type.ToString(),
            handover.Status.ToString(),
            handover.ServerReceivedAt);

    private static VehicleConditionDto ToConditionDto(VehicleCondition condition) =>
        new(
            condition.HandoverId.Value,
            condition.Odometer,
            condition.FuelLevel,
            condition.DamageNotes);

    private HandoverPhotoDto ToPhotoDto(HandoverPhoto photo)
    {
        var urlResult = _imageStorage.GetUrl(
            photo.StorageKey,
            StorageVisibility.Private,
            TimeSpan.FromMinutes(10));

        return new HandoverPhotoDto(
            photo.Id,
            photo.HandoverId.Value,
            photo.Corner.ToString(),
            photo.StorageKey,
            photo.FileHash,
            urlResult.IsSuccess ? urlResult.Value : string.Empty,
            photo.ClientCapturedAt,
            photo.CreatedAt);
    }

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
