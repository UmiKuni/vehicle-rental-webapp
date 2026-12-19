using CarRental.BuildingBlocks.Redis;
using CarRental.Modules.Payments.Contracts.Events;
using CarRental.Modules.Reporting.Data;
using CarRental.Modules.Reporting.Data.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Wolverine.Attributes;

namespace CarRental.Modules.Reporting.EventHandlers;

/// <summary>
/// Wolverine consumer for <see cref="PaymentRefunded"/>.
/// </summary>
[WolverineHandler]
[StickyHandler("reporting-events")]
public sealed class PaymentRefundedConsumer
{
    public Task Handle(PaymentRefunded message, IServiceProvider services, CancellationToken ct = default) =>
        Handle(
            message,
            services.GetRequiredService<IReportingRepository>(),
            services.GetRequiredService<ReportingDbContext>(),
            services.GetRequiredService<TimeProvider>(),
            ct,
            services.GetService<ICacheService>());

    internal Task Handle(
        PaymentRefunded message,
        IReportingRepository repository,
        ReportingDbContext dbContext,
        TimeProvider clock,
        CancellationToken ct = default,
        ICacheService? cacheService = null)
    {
        var rentRefunded = message.EffectiveRentRefundedAmount.Amount;
        if (message.IsLatePaymentRefund || rentRefunded <= 0m)
        {
            return ReportingEventHelpers.HandleStatsAndProjectionAsync(
                message.EventId,
                message.BookingId,
                message.OccurredAt,
                repository,
                dbContext,
                clock,
                _ => { },
                _ => { },
                ct,
                cacheService);
        }

        return ReportingEventHelpers.HandleStatsAndProjectionAsync(
            message.EventId,
            message.BookingId,
            message.OccurredAt,
            repository,
            dbContext,
            clock,
            stats => stats.ApplyPaymentRefunded(rentRefunded, message.OccurredAt),
            projection => projection.ApplyRefund(rentRefunded),
            ct,
            cacheService);
    }
}
