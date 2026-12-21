using System.Linq.Expressions;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Bookings.Contracts;
using CarRental.Modules.Bookings.Contracts.Dtos;
using CarRental.Modules.Notifications.Contracts.Enums;
using CarRental.Modules.Notifications.Data;
using CarRental.Modules.Notifications.Entities;
using CarRental.Modules.Notifications.EventHandlers;
using CarRental.Modules.Notifications.Services;
using CarRental.Modules.Payments.Contracts.Enums;
using CarRental.Modules.Payments.Contracts.Events;
using CarRental.Modules.Users.Contracts;
using CarRental.Modules.Users.Contracts.Dtos;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;
using Moq;
using Xunit;

namespace CarRental.Modules.Tests.Notifications;

public class NotificationConsumersTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 11, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task LatePaymentReceivedConsumer_ShouldDeliverEmailAndInAppWithIdempotencyKeys()
    {
        var store = new List<Notification>();
        var delivered = new List<(Notification Notification, UserContactDto Contact)>();
        var deliveryService = CreateDeliveryService(store, delivered);
        var bookingsMock = new Mock<IBookingApi>();

        var consumer = new LatePaymentReceivedConsumer(deliveryService, bookingsMock.Object);
        var eventId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var paymentId = Guid.NewGuid();
        var customerId = Guid.NewGuid();

        var @event = new LatePaymentReceivedForExpiredBooking(
            eventId,
            Now,
            bookingId,
            paymentId,
            customerId,
            Money.Of(5_000_000),
            PaymentMethod.VNPay,
            "VNP-LATE-777",
            "Booking expired before payment arrived");

        await consumer.Consume(@event);
        // Replay same event -> idempotent via dedup keys
        await consumer.Consume(@event);

        delivered.Should().HaveCount(2);
        store.Should().HaveCount(2);
        store.Should().ContainSingle(n =>
            n.UserId == customerId
            && n.Type == NotificationType.Email
            && n.DedupKey == $"late-payment:{eventId}:{customerId}"
            && n.Status == NotificationStatus.Sent
            && n.Content.Contains("within the next 24 hours"));
        store.Should().ContainSingle(n =>
            n.UserId == customerId
            && n.Type == NotificationType.InApp
            && n.DedupKey == $"inapp:late-payment:{eventId}:{customerId}"
            && n.Status == NotificationStatus.Sent);
    }

    [Fact]
    public async Task PaymentRefundedConsumer_ShouldDeliverEmailAndInAppWithIdempotencyKeys()
    {
        var store = new List<Notification>();
        var delivered = new List<(Notification Notification, UserContactDto Contact)>();
        var deliveryService = CreateDeliveryService(store, delivered);

        var customerId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var bookingsMock = new Mock<IBookingApi>();
        bookingsMock.Setup(b => b.GetByIdAsync(bookingId, Guid.Empty, true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new BookingDetailDto(
                bookingId,
                customerId,
                "Nguyen Van A",
                "0901234567",
                ownerId,
                Guid.NewGuid(),
                "51A-12345",
                "Toyota Camry",
                "Expired",
                Now.AddDays(1),
                Now.AddDays(3),
                "District 1",
                2_000_000m,
                3_000_000m,
                null,
                Now.AddHours(-13),
                [],
                [])));

        var consumer = new PaymentRefundedConsumer(deliveryService, bookingsMock.Object);
        var eventId = Guid.NewGuid();
        var @event = new PaymentRefunded(
            eventId,
            Now,
            bookingId,
            Guid.NewGuid(),
            Money.Of(5_000_000),
            IsFullRefund: true,
            "Automatic refund: payment received after booking expired");

        await consumer.Consume(@event);
        await consumer.Consume(@event);

        delivered.Should().HaveCount(2);
        store.Should().HaveCount(2);
        store.Should().ContainSingle(n =>
            n.UserId == customerId
            && n.Type == NotificationType.Email
            && n.DedupKey == $"payment-refunded:{eventId}:{customerId}"
            && n.Status == NotificationStatus.Sent
            && n.Content.Contains("full refund"));
        store.Should().ContainSingle(n =>
            n.UserId == customerId
            && n.Type == NotificationType.InApp
            && n.DedupKey == $"inapp:payment-refunded:{eventId}:{customerId}"
            && n.Status == NotificationStatus.Sent);
    }

    [Fact]
    public async Task CreateAndDeliverAsync_WhenInAppUserIsOffline_ShouldLeaveNotificationPending()
    {
        var store = new List<Notification>();
        var delivered = new List<(Notification Notification, UserContactDto Contact)>();
        var deliveryService = CreateDeliveryService(store, delivered, deliveryAccepted: false);

        var result = await deliveryService.CreateAndDeliverAsync(
            Guid.NewGuid(),
            NotificationType.InApp,
            "Your booking is confirmed.",
            $"offline-inapp:{Guid.NewGuid():N}",
            Now);

        result.IsSuccess.Should().BeTrue();
        result.Value.Status.Should().Be(NotificationStatus.Pending);
        result.Value.SentAt.Should().BeNull();
        store.Should().ContainSingle();
        delivered.Should().BeEmpty();
    }

    private static NotificationDeliveryService CreateDeliveryService(
        List<Notification> store,
        List<(Notification Notification, UserContactDto Contact)> delivered,
        bool deliveryAccepted = true)
    {
        var dbSetMock = CreateMockDbSet(store);
        var dbMock = new Mock<NotificationsDbContext>(new DbContextOptionsBuilder<NotificationsDbContext>().Options);
        dbMock.Setup(d => d.Set<Notification>()).Returns(dbSetMock.Object);
        dbMock.Setup(d => d.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        var usersMock = new Mock<IUsersApi>();
        usersMock.Setup(u => u.GetContactAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid uid, CancellationToken _) =>
                Result.Success(new UserContactDto(uid, "customer@example.com", "0901234567", "Customer")));

        var providerMock = new Mock<INotificationDeliveryProvider>();
        providerMock.Setup(p => p.DeliverAsync(It.IsAny<Notification>(), It.IsAny<UserContactDto>(), It.IsAny<CancellationToken>()))
            .Callback<Notification, UserContactDto, CancellationToken>((n, c, _) =>
            {
                if (deliveryAccepted)
                    delivered.Add((n, c));
            })
            .ReturnsAsync(deliveryAccepted);

        var clockMock = new Mock<TimeProvider>();
        clockMock.Setup(c => c.GetUtcNow()).Returns(Now);

        return new NotificationDeliveryService(dbMock.Object, usersMock.Object, providerMock.Object, clockMock.Object);
    }

    private static Mock<DbSet<T>> CreateMockDbSet<T>(List<T> data) where T : class
    {
        var mockSet = new Mock<DbSet<T>>();
        mockSet.As<IAsyncEnumerable<T>>()
            .Setup(m => m.GetAsyncEnumerator(It.IsAny<CancellationToken>()))
            .Returns(() => new TestAsyncEnumerator<T>(data.GetEnumerator()));
        mockSet.As<IQueryable<T>>()
            .Setup(m => m.Provider)
            .Returns(() => new TestAsyncQueryProvider<T>(data.AsQueryable().Provider));
        mockSet.As<IQueryable<T>>()
            .Setup(m => m.Expression)
            .Returns(() => data.AsQueryable().Expression);
        mockSet.As<IQueryable<T>>()
            .Setup(m => m.ElementType)
            .Returns(() => data.AsQueryable().ElementType);
        mockSet.As<IQueryable<T>>()
            .Setup(m => m.GetEnumerator())
            .Returns(() => data.GetEnumerator());
        mockSet.Setup(m => m.Add(It.IsAny<T>()))
            .Callback<T>(data.Add);
        return mockSet;
    }

    private sealed class TestAsyncQueryProvider<TEntity>(IQueryProvider inner) : IAsyncQueryProvider
    {
        public IQueryable CreateQuery(Expression expression) => new TestAsyncEnumerable<TEntity>(expression);
        public IQueryable<TElement> CreateQuery<TElement>(Expression expression) => new TestAsyncEnumerable<TElement>(expression);
        public object? Execute(Expression expression) => inner.Execute(expression);
        public TResult Execute<TResult>(Expression expression) => inner.Execute<TResult>(expression);

        public TResult ExecuteAsync<TResult>(Expression expression, CancellationToken cancellationToken = default)
        {
            var expectedResultType = typeof(TResult).GetGenericArguments()[0];
            var executionResult = typeof(IQueryProvider)
                .GetMethod(nameof(IQueryProvider.Execute), 1, [typeof(Expression)])!
                .MakeGenericMethod(expectedResultType)
                .Invoke(this, [expression]);

            return (TResult)typeof(Task)
                .GetMethod(nameof(Task.FromResult))!
                .MakeGenericMethod(expectedResultType)
                .Invoke(null, [executionResult])!;
        }
    }

    private sealed class TestAsyncEnumerable<T> : EnumerableQuery<T>, IAsyncEnumerable<T>, IQueryable<T>
    {
        public TestAsyncEnumerable(IEnumerable<T> enumerable) : base(enumerable) { }
        public TestAsyncEnumerable(Expression expression) : base(expression) { }
        IQueryProvider IQueryable.Provider => new TestAsyncQueryProvider<T>(this);
        public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
            new TestAsyncEnumerator<T>(this.AsEnumerable().GetEnumerator());
    }

    private sealed class TestAsyncEnumerator<T>(IEnumerator<T> inner) : IAsyncEnumerator<T>
    {
        public T Current => inner.Current;
        public ValueTask<bool> MoveNextAsync() => new(inner.MoveNext());
        public ValueTask DisposeAsync()
        {
            inner.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
