using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.IntegrationTests.Fixtures;
using CarRental.Modules.Availability.Contracts;
using CarRental.Modules.Availability.Contracts.Enums;
using CarRental.Modules.Availability.Data;
using CarRental.Modules.Availability.Services;
using CarRental.Modules.Bookings.Contracts;
using CarRental.Modules.Bookings.Contracts.Dtos;
using CarRental.Modules.Bookings.Contracts.Enums;
using CarRental.Modules.Bookings.Services;
using CarRental.Modules.Fleet.Contracts.Enums;
using CarRental.Modules.Fleet.Data;
using CarRental.Modules.Fleet.Entities;
using CarRental.Modules.Notifications.Contracts.Enums;
using CarRental.Modules.Notifications.Data;
using CarRental.Modules.Payments.Contracts.Dtos;
using CarRental.Modules.Payments.Contracts.Enums;
using CarRental.Modules.Payments.Data;
using CarRental.Modules.Payments.Services;
using CarRental.Modules.Pricing.Contracts.Dtos;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace CarRental.IntegrationTests.Bookings;

public class BookingHoldAndLatePaymentIntegrationTests : IntegrationTestBase
{
    private const string MockWebhookSecret = "integration-mock-webhook-secret";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly MutableTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private WebApplicationFactory<Program>? _timedFactory;

    public BookingHoldAndLatePaymentIntegrationTests(CarRentalApiFactory factory) : base(factory)
    {
    }

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        _clock.SetUtcNow(DateTimeOffset.UtcNow.AddHours(-14));

        _timedFactory ??= Factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Payments:UseMockGateway"] = "true",
                    ["Payments:WebhookSecret"] = MockWebhookSecret,
                    ["Payments:CheckoutCutoffBufferMinutes"] = "5",
                    ["Payments:LatePaymentRefundIntervalHours"] = "24",
                    ["Payments:LatePaymentRefundMaxAttempts"] = "5"
                });
            });

            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(_clock);
            });
        });
    }

    public override async Task DisposeAsync()
    {
        if (_timedFactory is not null)
        {
            await _timedFactory.DisposeAsync();
            _timedFactory = null;
        }

        await base.DisposeAsync();
    }

    private HttpClient CreateTimedClient(HttpClient? authSource = null)
    {
        var client = _timedFactory!.CreateClient();
        if (authSource?.DefaultRequestHeaders.Authorization is { } authHeader)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(authHeader.Scheme, authHeader.Parameter);
        }

        return client;
    }

    private async Task<Guid> SeedPublishedVehicleAsync(HttpClient ownerClient, Guid ownerId, string plateNumber)
    {
        Guid vehicleId;
        using (var scope = _timedFactory!.Services.CreateScope())
        {
            var fleetDb = scope.ServiceProvider.GetRequiredService<FleetDbContext>();
            var brand = VehicleBrand.Create(Guid.NewGuid(), $"Toyota-{plateNumber}").Value;
            var model = VehicleModel.Create(Guid.NewGuid(), brand.Id, "Camry", VehicleType.Car).Value;
            var vehicle = Vehicle.Create(
                ownerId,
                plateNumber,
                brand.Id,
                model.Id,
                TransmissionType.Auto,
                5,
                new GeoPoint(10.7769, 106.7009),
                "District 1, HCMC",
                VehicleType.Car).Value;

            vehicle.AddImage("vehicles/hold-sync-1.jpg");
            vehicle.AddImage("vehicles/hold-sync-2.jpg");
            vehicle.AddImage("vehicles/hold-sync-3.jpg");
            vehicle.SubmitForApproval().IsSuccess.Should().BeTrue();
            vehicle.Approve(Guid.NewGuid(), _clock.GetUtcNow()).IsSuccess.Should().BeTrue();

            fleetDb.VehicleBrands.Add(brand);
            fleetDb.VehicleModels.Add(model);
            fleetDb.Vehicles.Add(vehicle);
            await fleetDb.SaveChangesAsync();

            vehicleId = vehicle.Id.Value;
        }

        var pricingResponse = await ownerClient.PutAsJsonAsync(
            $"/api/pricing/vehicles/{vehicleId}",
            new ConfigurePricingDto(
                HourlyRate: null,
                WeekdayRate: new Money(1_000_000, "VND"),
                WeekendRate: new Money(1_000_000, "VND"),
                DepositAmount: new Money(3_000_000, "VND"),
                KmLimit: 300,
                OverKmFee: new Money(5_000, "VND"),
                CleaningFee: new Money(100_000, "VND"),
                OwnerId: Guid.Empty));
        pricingResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        return vehicleId;
    }

    [Fact]
    public async Task LateOwnerApprovalAtTPlus11h_ShouldExtendHoldPastTPlus12hAndConfirmBookedAtTPlus12h30m()
    {
        var t0 = DateTimeOffset.UtcNow.AddHours(-14);
        _clock.SetUtcNow(t0);

        var (baseOwnerClient, ownerId) = await CreateAuthenticatedOwnerClientAsync(
            "owner_hold_sync@example.com",
            "0902220001",
            taxCode: "0102030801");
        var (baseCustomer1Client, _) = await CreateAuthenticatedCustomerClientAsync(
            "cust1_hold_sync@example.com",
            "0902220002");
        var (baseCustomer2Client, _) = await CreateAuthenticatedCustomerClientAsync(
            "cust2_hold_sync@example.com",
            "0902220003");

        using var ownerClient = CreateTimedClient(baseOwnerClient);
        using var customer1Client = CreateTimedClient(baseCustomer1Client);
        using var customer2Client = CreateTimedClient(baseCustomer2Client);

        var vehicleId = await SeedPublishedVehicleAsync(ownerClient, ownerId, "51A-811.01");
        var rentalStart = DateTimeOffset.UtcNow.AddDays(4);
        var rentalEnd = rentalStart.AddDays(2);

        // 1. T+0h: Customer 1 creates booking (Pending, Availability hold expires at T+12h)
        var createResp = await customer1Client.PostAsJsonAsync(
            "/api/bookings",
            new CreateBookingRequest(vehicleId, rentalStart, rentalEnd, "District 1, HCMC", false, null));
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await createResp.Content.ReadFromJsonAsync<BookingDetailDto>())!;
        created.Status.Should().Be(nameof(BookingStatus.Pending));
        created.HoldExpiresAt.Should().BeCloseTo(t0.AddHours(12), TimeSpan.FromSeconds(2));

        // HND-04: Verify over-km pricing snapshot was persisted in PostgreSQL at booking creation
        using (var scope = _timedFactory!.Services.CreateScope())
        {
            var bookingApi = scope.ServiceProvider.GetRequiredService<IBookingApi>();
            var detailsResult = await bookingApi.GetRentalDetailsAsync(created.Id);
            detailsResult.IsSuccess.Should().BeTrue();
            detailsResult.Value.KmLimitPerDay.Should().Be(300);
            detailsResult.Value.OverKmFeePerKm.Should().Be(5_000m);
        }

        // 2. T+11h: Owner approves booking -> Confirmed, PaymentDeadline = T+13h, Availability hold extended to T+13h
        _clock.SetUtcNow(t0.AddHours(11));
        var approveResp = await ownerClient.PutAsync($"/api/bookings/{created.Id}/approve", null);
        approveResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var approved = (await approveResp.Content.ReadFromJsonAsync<BookingDetailDto>())!;
        approved.Status.Should().Be(nameof(BookingStatus.Confirmed));
        approved.HoldExpiresAt.Should().BeCloseTo(t0.AddHours(13), TimeSpan.FromSeconds(2));

        // 3. T+12h05m: Run both ExpiredHoldCleanupService and BookingExpirationService -> hold and booking survive!
        _clock.SetUtcNow(t0.AddHours(12).AddMinutes(5));
        using (var scope = _timedFactory!.Services.CreateScope())
        {
            var holdCleanup = scope.ServiceProvider.GetServices<Microsoft.Extensions.Hosting.IHostedService>()
                .OfType<ExpiredHoldCleanupService>()
                .Single();
            var bookingExpiration = scope.ServiceProvider.GetServices<Microsoft.Extensions.Hosting.IHostedService>()
                .OfType<BookingExpirationService>()
                .Single();

            (await holdCleanup.CleanupExpiredHoldsOnceAsync()).Should().Be(0);
            (await bookingExpiration.ExpireOnceAsync()).Should().Be(0);
        }

        // Customer 2 cannot steal the slot at T+12h05m
        var stealAttempt = await customer2Client.PostAsJsonAsync(
            "/api/bookings",
            new CreateBookingRequest(vehicleId, rentalStart, rentalEnd, "District 3, HCMC", false, null));
        stealAttempt.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 4. T+12h30m: Customer 1 pays -> Booking transitions to Paid and CalendarEntry becomes Booked
        _clock.SetUtcNow(t0.AddHours(12).AddMinutes(30));
        using (var scope = _timedFactory.Services.CreateScope())
        {
            var bookingApi = scope.ServiceProvider.GetRequiredService<IBookingApi>();
            var markPaid = await bookingApi.MarkPaidAsync(created.Id, Guid.NewGuid(), _clock.GetUtcNow());
            markPaid.IsSuccess.Should().BeTrue();
        }

        using (var scope = _timedFactory.Services.CreateScope())
        {
            var availabilityDb = scope.ServiceProvider.GetRequiredService<AvailabilityDbContext>();
            var entry = await availabilityDb.CalendarEntries
                .AsNoTracking()
                .SingleAsync(e => e.BookingId == created.Id);
            entry.Type.Should().Be(CalendarEntryType.Booked);
            entry.ExpiresAt.Should().BeNull();
        }
    }

    [Fact]
    public async Task LateWebhookAfterTPlus13hExpiration_ShouldRecordLatePaymentNotifyCustomerAndRefundVia24hWorker()
    {
        var t0 = DateTimeOffset.UtcNow.AddHours(-14);
        _clock.SetUtcNow(t0);

        var (baseOwnerClient, ownerId) = await CreateAuthenticatedOwnerClientAsync(
            "owner_late_pay@example.com",
            "0902220011",
            taxCode: "0102030802");
        var (baseCustomerClient, customerId) = await CreateAuthenticatedCustomerClientAsync(
            "cust_late_pay@example.com",
            "0902220012");

        using var ownerClient = CreateTimedClient(baseOwnerClient);
        using var customerClient = CreateTimedClient(baseCustomerClient);
        using var anonymousClient = CreateTimedClient();

        var vehicleId = await SeedPublishedVehicleAsync(ownerClient, ownerId, "51A-811.02");
        var rentalStart = DateTimeOffset.UtcNow.AddDays(5);
        var rentalEnd = rentalStart.AddDays(2);

        // 1. T+0h: Create booking -> T+11h: Approve (PaymentDeadline = T+13h)
        var createResp = await customerClient.PostAsJsonAsync(
            "/api/bookings",
            new CreateBookingRequest(vehicleId, rentalStart, rentalEnd, "District 1, HCMC", false, null));
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await createResp.Content.ReadFromJsonAsync<BookingDetailDto>())!;

        _clock.SetUtcNow(t0.AddHours(11));
        var approveResp = await ownerClient.PutAsync($"/api/bookings/{created.Id}/approve", null);
        approveResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 2. T+12h45m (15m remaining -> capped at T+12h55m = PaymentDeadline - 5m): Initiate checkout succeeds
        _clock.SetUtcNow(t0.AddHours(12).AddMinutes(45));
        var checkoutResp = await customerClient.PostAsJsonAsync(
            "/api/payments/checkout",
            new InitiatePaymentRequest(created.Id, "VNPay", "https://localhost:5173/payment/result"));
        checkoutResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var checkout = (await checkoutResp.Content.ReadFromJsonAsync<PaymentCheckoutDto>(JsonOptions))!;
        checkout.ExpiresAt.Should().BeCloseTo(t0.AddHours(12).AddMinutes(55), TimeSpan.FromSeconds(2));

        // 3. T+12h56m (inside final 5m cutoff buffer): New checkout rejected with 409 Conflict
        _clock.SetUtcNow(t0.AddHours(12).AddMinutes(56));
        var cutoffResp = await customerClient.PostAsJsonAsync(
            "/api/payments/checkout",
            new InitiatePaymentRequest(created.Id, "VNPay", "https://localhost:5173/payment/result"));
        cutoffResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 4. T+13h05m: Booking expires and BookingExpired consumer marks pending Payment as Failed
        _clock.SetUtcNow(t0.AddHours(13).AddMinutes(5));
        using (var scope = _timedFactory!.Services.CreateScope())
        {
            var bookingExpiration = scope.ServiceProvider.GetServices<Microsoft.Extensions.Hosting.IHostedService>()
                .OfType<BookingExpirationService>()
                .Single();
            (await bookingExpiration.ExpireOnceAsync()).Should().Be(1);
        }

        // Poll until Wolverine processes BookingExpired -> Payment.Status == Failed
        var paymentCancelled = false;
        var pollDeadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (DateTimeOffset.UtcNow < pollDeadline)
        {
            using var scope = _timedFactory.Services.CreateScope();
            var paymentsDb = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
            var p = await paymentsDb.Payments.AsNoTracking().SingleAsync(x => x.BookingId == created.Id);
            if (p.Status == PaymentStatus.Failed)
            {
                paymentCancelled = true;
                break;
            }

            await Task.Delay(150);
        }

        paymentCancelled.Should().BeTrue();

        // 5. T+13h06m: Late real-money gateway webhook arrives after booking expired
        _clock.SetUtcNow(t0.AddHours(13).AddMinutes(6));
        var lateWebhookResp = await anonymousClient.PostAsJsonAsync(
            "/api/payments/webhook",
            new PaymentWebhookRequest(
                "VNP-LATE-E2E-001",
                checkout.PaymentId.ToString(),
                checkout.Amount,
                "00",
                MockWebhookSecret));
        lateWebhookResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Verify LatePaymentRefund(Pending) recorded, no Deposit created, Booking still Expired
        using (var scope = _timedFactory.Services.CreateScope())
        {
            var paymentsDb = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
            var lateRecord = await paymentsDb.LatePaymentRefunds
                .AsNoTracking()
                .SingleAsync(r => r.GatewayTransactionId == "VNP-LATE-E2E-001");
            lateRecord.Status.Should().Be(LatePaymentRefundStatus.Pending);
            lateRecord.BookingId.Should().Be(created.Id);
            lateRecord.CustomerId.Should().Be(customerId);
            lateRecord.Amount.Amount.Should().Be((long)checkout.Amount);

            (await paymentsDb.Deposits.AsNoTracking().AnyAsync(d => d.BookingId == created.Id))
                .Should().BeFalse();
        }

        // Poll until LatePaymentReceivedConsumer delivers Email + InApp notifications
        var lateNotified = false;
        pollDeadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (DateTimeOffset.UtcNow < pollDeadline)
        {
            using var scope = _timedFactory.Services.CreateScope();
            var notifDb = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            var notifs = await notifDb.Notifications
                .AsNoTracking()
                .Where(n => n.UserId == customerId && n.DedupKey.Contains("late-payment:"))
                .ToListAsync();
            if (notifs.Any(n => n.Type == NotificationType.Email)
                && notifs.Any(n => n.Type == NotificationType.InApp))
            {
                lateNotified = true;
                break;
            }

            await Task.Delay(150);
        }

        lateNotified.Should().BeTrue();

        // 6. Advance 24h -> Run LatePaymentRefundService -> status transitions to Refunded + customer notified
        _clock.SetUtcNow(t0.AddHours(37).AddMinutes(6));
        using (var scope = _timedFactory.Services.CreateScope())
        {
            var refundWorker = scope.ServiceProvider.GetServices<Microsoft.Extensions.Hosting.IHostedService>()
                .OfType<LatePaymentRefundService>()
                .Single();
            (await refundWorker.ProcessPendingRefundsOnceAsync()).Should().Be(1);
        }

        using (var scope = _timedFactory.Services.CreateScope())
        {
            var paymentsDb = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
            var refundedRecord = await paymentsDb.LatePaymentRefunds
                .AsNoTracking()
                .SingleAsync(r => r.GatewayTransactionId == "VNP-LATE-E2E-001");
            refundedRecord.Status.Should().Be(LatePaymentRefundStatus.Refunded);
            refundedRecord.RefundTransactionId.Should().NotBeNullOrWhiteSpace();
            refundedRecord.RefundedAt.Should().NotBeNull();
        }

        var refundNotified = false;
        pollDeadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (DateTimeOffset.UtcNow < pollDeadline)
        {
            using var scope = _timedFactory.Services.CreateScope();
            var notifDb = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            var notifs = await notifDb.Notifications
                .AsNoTracking()
                .Where(n => n.UserId == customerId && n.DedupKey.Contains("payment-refunded:"))
                .ToListAsync();
            if (notifs.Any(n => n.Type == NotificationType.Email)
                && notifs.Any(n => n.Type == NotificationType.InApp))
            {
                refundNotified = true;
                break;
            }

            await Task.Delay(150);
        }

        refundNotified.Should().BeTrue();
    }

    private sealed class MutableTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
    {
        private long _utcTicks = initialUtcNow.UtcDateTime.Ticks;

        public override DateTimeOffset GetUtcNow() =>
            new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

        public void SetUtcNow(DateTimeOffset value) =>
            Interlocked.Exchange(ref _utcTicks, value.UtcDateTime.Ticks);
    }
}
