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

    internal async Task Handle(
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
            if (message.EventId == Guid.Empty)
                return;

            if (await repository.HasEventBeenProcessedAsync(message.EventId, ct))
                return;

            repository.MarkEventProcessed(Entities.ProcessedEvent.Create(message.EventId, clock.GetUtcNow()));
            await dbContext.SaveChangesAsync(ct);
            return;
        }

        await ReportingEventHelpers.HandleStatsAndProjectionAsync(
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
