using CarRental.BuildingBlocks.Redis;
using CarRental.Modules.Bookings.Contracts.Events;
using CarRental.Modules.Handover.Contracts.Enums;
using CarRental.Modules.Handover.Contracts.Events;
using CarRental.Modules.Reporting.Data;
using CarRental.Modules.Reporting.Data.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Wolverine.Attributes;

namespace CarRental.Modules.Reporting.EventHandlers;

[WolverineHandler]
[StickyHandler("reporting-events")]
public sealed class ReportingBookingLifecycleHandlers
{
    public Task Handle(BookingConfirmed message, IServiceProvider services, CancellationToken ct = default) =>
        Handle(
            message,
            services.GetRequiredService<IReportingRepository>(),
            services.GetRequiredService<ReportingDbContext>(),
            services.GetRequiredService<TimeProvider>(),
            ct,
            services.GetService<ICacheService>());

    public Task Handle(BookingPaid message, IServiceProvider services, CancellationToken ct = default) =>
        Handle(
            message,
            services.GetRequiredService<IReportingRepository>(),
            services.GetRequiredService<ReportingDbContext>(),
            services.GetRequiredService<TimeProvider>(),
            ct,
            services.GetService<ICacheService>());

    public Task Handle(BookingRejected message, IServiceProvider services, CancellationToken ct = default) =>
        Handle(
            message,
            services.GetRequiredService<IReportingRepository>(),
            services.GetRequiredService<ReportingDbContext>(),
            services.GetRequiredService<TimeProvider>(),
            ct,
            services.GetService<ICacheService>());

    public Task Handle(BookingExpired message, IServiceProvider services, CancellationToken ct = default) =>
        Handle(
            message,
            services.GetRequiredService<IReportingRepository>(),
            services.GetRequiredService<ReportingDbContext>(),
            services.GetRequiredService<TimeProvider>(),
            ct,
            services.GetService<ICacheService>());

    public Task Handle(BookingCompleted message, IServiceProvider services, CancellationToken ct = default) =>
        Handle(
            message,
            services.GetRequiredService<IReportingRepository>(),
            services.GetRequiredService<ReportingDbContext>(),
            services.GetRequiredService<TimeProvider>(),
            ct,
            services.GetService<ICacheService>());

    public Task Handle(HandoverConfirmed message, IServiceProvider services, CancellationToken ct = default) =>
        Handle(
            message,
            services.GetRequiredService<IReportingRepository>(),
            services.GetRequiredService<ReportingDbContext>(),
            services.GetRequiredService<TimeProvider>(),
            ct,
            services.GetService<ICacheService>());

    internal Task Handle(
        BookingConfirmed message,
        IReportingRepository repository,
        ReportingDbContext dbContext,
        TimeProvider clock,
        CancellationToken ct = default,
        ICacheService? cacheService = null) =>
        ReportingEventHelpers.HandleProjectionTransitionAsync(
            message.EventId,
            message.BookingId,
            repository,
            dbContext,
            clock,
            p => p.MarkConfirmed(),
            ct,
            cacheService,
            message.OccurredAt);

    internal Task Handle(
        BookingPaid message,
        IReportingRepository repository,
        ReportingDbContext dbContext,
        TimeProvider clock,
        CancellationToken ct = default,
        ICacheService? cacheService = null) =>
        ReportingEventHelpers.HandleProjectionTransitionAsync(
            message.EventId,
            message.BookingId,
            repository,
            dbContext,
            clock,
            p => p.MarkPaid(message.OccurredAt),
            ct,
            cacheService,
            message.OccurredAt);

    internal Task Handle(
        BookingRejected message,
        IReportingRepository repository,
        ReportingDbContext dbContext,
        TimeProvider clock,
        CancellationToken ct = default,
        ICacheService? cacheService = null) =>
        ReportingEventHelpers.HandleProjectionTransitionAsync(
            message.EventId,
            message.BookingId,
            repository,
            dbContext,
            clock,
            p => p.MarkRejected(),
            ct,
            cacheService,
            message.OccurredAt);

    internal Task Handle(
        BookingExpired message,
        IReportingRepository repository,
        ReportingDbContext dbContext,
        TimeProvider clock,
        CancellationToken ct = default,
        ICacheService? cacheService = null) =>
        ReportingEventHelpers.HandleProjectionTransitionAsync(
            message.EventId,
            message.BookingId,
            repository,
            dbContext,
            clock,
            p => p.MarkExpired(),
            ct,
            cacheService,
            message.OccurredAt);

    internal Task Handle(
        BookingCompleted message,
        IReportingRepository repository,
        ReportingDbContext dbContext,
        TimeProvider clock,
        CancellationToken ct = default,
        ICacheService? cacheService = null) =>
        ReportingEventHelpers.HandleProjectionTransitionAsync(
            message.EventId,
            message.BookingId,
            repository,
            dbContext,
            clock,
            p => p.MarkCompleted(message.OccurredAt),
            ct,
            cacheService,
            message.OccurredAt);

    internal Task Handle(
        HandoverConfirmed message,
        IReportingRepository repository,
        ReportingDbContext dbContext,
        TimeProvider clock,
        CancellationToken ct = default,
        ICacheService? cacheService = null) =>
        ReportingEventHelpers.HandleProjectionTransitionAsync(
            message.EventId,
            message.BookingId,
            repository,
            dbContext,
            clock,
            p =>
            {
                if (string.Equals(message.Type, nameof(HandoverType.Pickup), StringComparison.OrdinalIgnoreCase))
                    p.MarkInProgress();
            },
            ct,
            cacheService,
            message.OccurredAt);
}
