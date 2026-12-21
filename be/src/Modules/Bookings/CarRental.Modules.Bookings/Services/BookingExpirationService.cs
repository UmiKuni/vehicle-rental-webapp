using CarRental.BuildingBlocks.Messaging;
using CarRental.BuildingBlocks.Redis;
using CarRental.Modules.Availability.Contracts;
using CarRental.Modules.Bookings.Contracts.Events;
using CarRental.Modules.Bookings.Data;
using CarRental.Modules.Bookings.Data.Repositories;
using CarRental.Modules.Bookings.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CarRental.Modules.Bookings.Services;

internal sealed class BookingExpirationService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan LeaderLockTtl = TimeSpan.FromSeconds(55);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _clock;
    private readonly ILogger<BookingExpirationService> _logger;
    private readonly IDistributedLockProvider _lockProvider;

    public BookingExpirationService(
        IServiceScopeFactory scopeFactory,
        TimeProvider clock,
        ILogger<BookingExpirationService> logger,
        IDistributedLockProvider? lockProvider = null)
    {
        _scopeFactory = scopeFactory;
        _clock = clock;
        _logger = logger;
        _lockProvider = lockProvider ?? new InMemoryDistributedLockProvider();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Interval, _clock, stoppingToken);
                await ExpireOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while expiring overdue bookings.");
            }
        }
    }

    public async Task<int> ExpireOnceAsync(CancellationToken ct = default)
    {
        await using var leaderLock = await _lockProvider.TryAcquireAsync(
            "lock:job:booking-expiration",
            LeaderLockTtl,
            TimeSpan.Zero,
            failOpen: false,
            ct);

        if (leaderLock is null)
            return 0;

        using var scope = _scopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IBookingRepository>();
        var dbContext = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        var availabilityApi = scope.ServiceProvider.GetRequiredService<IAvailabilityApi>();
        var eventOutbox = scope.ServiceProvider.GetRequiredService<IEventOutbox>();

        var now = _clock.GetUtcNow();
        var holdCutoff = now - Booking.PendingHoldDuration;

        var pendingIds = await repository.GetExpiredPendingIdsAsync(holdCutoff, ct: ct);
        var confirmedIds = await repository.GetExpiredConfirmedIdsAsync(now, ct: ct);

        var candidateIds = pendingIds.Concat(confirmedIds).Distinct().ToList();
        if (candidateIds.Count == 0)
            return 0;

        var expiredCount = 0;

        foreach (var id in candidateIds)
        {
            repository.ClearChangeTracker();

            var booking = await repository.GetByIdAsync(id, ct);
            if (booking is null)
                continue;

            var expireResult = booking.Expire(now);
            if (expireResult.IsFailure)
                continue;

            var expiredEvent = new BookingExpired(Guid.CreateVersion7(), now, booking.Id.Value, expireResult.Value);

            try
            {
                await eventOutbox.SaveChangesAndPublishAsync(dbContext, expiredEvent, ct);
            }
            catch (DbUpdateConcurrencyException ex)
            {
                _logger.LogWarning(ex, "Concurrent booking update prevented expiring Booking {BookingId}; continuing with remaining candidates.", id.Value);
                repository.ClearChangeTracker();
                continue;
            }

            expiredCount++;

            try
            {
                var releaseResult = await availabilityApi.ReleaseHoldAsync(booking.VehicleId, booking.Id.Value, ct);
                if (releaseResult.IsFailure)
                {
                    _logger.LogWarning(
                        "Failed to release availability hold for expired Booking {BookingId}: {ErrorCode} {ErrorMessage}",
                        booking.Id.Value,
                        releaseResult.Error.Code,
                        releaseResult.Error.Message);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Exception releasing availability hold for expired Booking {BookingId}.", booking.Id.Value);
            }
        }

        if (expiredCount > 0)
            _logger.LogInformation("Expired {ExpiredBookingCount} overdue booking(s).", expiredCount);

        return expiredCount;
    }
}
