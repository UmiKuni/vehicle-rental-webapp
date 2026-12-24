using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Storage;
using CarRental.Modules.Audit.Data;
using CarRental.Modules.Audit.Entities;
using CarRental.Modules.Availability.Contracts.Enums;
using CarRental.Modules.Availability.Data;
using CarRental.Modules.Availability.Entities;
using CarRental.Modules.Bookings.Contracts.Enums;
using CarRental.Modules.Bookings.Data;
using CarRental.Modules.Bookings.Entities;
using CarRental.Modules.Fleet.Contracts.Enums;
using CarRental.Modules.Fleet.Data;
using CarRental.Modules.Fleet.Entities;
using CarRental.Modules.Handover.Contracts.Enums;
using CarRental.Modules.Handover.Data;
using CarRental.Modules.Handover.Entities;
using CarRental.Modules.Notifications.Contracts.Enums;
using CarRental.Modules.Notifications.Data;
using CarRental.Modules.Notifications.Entities;
using CarRental.Modules.Payments.Contracts.Enums;
using CarRental.Modules.Payments.Data;
using CarRental.Modules.Payments.Entities;
using CarRental.Modules.Pricing.Data;
using CarRental.Modules.Pricing.Entities;
using CarRental.Modules.Reporting.Data;
using CarRental.Modules.Reporting.Entities;
using CarRental.Modules.Reviews.Data;
using CarRental.Modules.Reviews.Entities;
using CarRental.Modules.Search.Data;
using CarRental.Modules.Search.Entities;
using CarRental.Modules.Support.Data;
using CarRental.Modules.Support.Entities;
using CarRental.Modules.Users.Data;
using CarRental.Modules.Users.Entities;
using CarRental.Modules.Users.Contracts.Enums;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Api.Extensions;

public static class DevelopmentDataSeeder
{
    private const string AdminEmail = "admin.seed@example.com";
    private const string OwnerEmail = "owner.seed@example.com";
    private const string CustomerEmail = "customer.seed@example.com";
    private const string SeedPassword = "Password123!";
    private const string SeedVehiclePlateNumber = "51A-100.01";
    private static readonly Guid AdminId = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid SeedBookingId = Guid.Parse("00000000-0000-0000-0000-000000000301");
    private static readonly Guid SeedCompletedBookingId = Guid.Parse("00000000-0000-0000-0000-000000000302");
    private static readonly byte[] MinimalJpegBytes = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0xFF, 0xD9];
    private static readonly (
        string Email,
        string Phone,
        string Name,
        string Address,
        DocumentVerificationStatus? IdStatus,
        DocumentVerificationStatus? DriverLicenseStatus)[] AdditionalCustomers =
    [
        ("customer.verified.seed@example.com", "0900000110", "Verified Seed Customer", "10 Nguyen Hue, Ho Chi Minh City", DocumentVerificationStatus.Verified, DocumentVerificationStatus.Verified),
        ("customer.id-verified.seed@example.com", "0900000111", "ID-Verified Seed Customer", "11 Nguyen Hue, Ho Chi Minh City", DocumentVerificationStatus.Verified, null),
        ("customer.license-verified.seed@example.com", "0900000112", "License-Verified Seed Customer", "12 Nguyen Hue, Ho Chi Minh City", null, DocumentVerificationStatus.Verified),
        ("customer.documents-pending.seed@example.com", "0900000113", "Pending Seed Customer", "13 Nguyen Hue, Ho Chi Minh City", DocumentVerificationStatus.Pending, DocumentVerificationStatus.Pending),
        ("customer.unverified.seed@example.com", "0900000114", "Unverified Seed Customer", "14 Nguyen Hue, Ho Chi Minh City", null, null)
    ];

    private static readonly (Guid Id, string Name)[] Brands =
    [
        (Guid.Parse("00000000-0000-0000-0000-000000000101"), "Toyota"),
        (Guid.Parse("00000000-0000-0000-0000-000000000102"), "VinFast"),
        (Guid.Parse("00000000-0000-0000-0000-000000000103"), "Honda"),
        (Guid.Parse("00000000-0000-0000-0000-000000000104"), "Hyundai"),
        (Guid.Parse("00000000-0000-0000-0000-000000000105"), "Mazda"),
        (Guid.Parse("00000000-0000-0000-0000-000000000106"), "Kia"),
        (Guid.Parse("00000000-0000-0000-0000-000000000107"), "Mitsubishi"),
        (Guid.Parse("00000000-0000-0000-0000-000000000108"), "Ford"),
        (Guid.Parse("00000000-0000-0000-0000-000000000109"), "Yamaha"),
        (Guid.Parse("00000000-0000-0000-0000-000000000110"), "Piaggio"),
        (Guid.Parse("00000000-0000-0000-0000-000000000111"), "Suzuki")
    ];

    private static readonly (Guid Id, Guid BrandId, string Name, VehicleType VehicleType)[] Models =
    [
        (Guid.Parse("00000000-0000-0000-0000-000000000201"), Brands[0].Id, "Vios", VehicleType.Car),
        (Guid.Parse("00000000-0000-0000-0000-000000000202"), Brands[0].Id, "Camry", VehicleType.Car),
        (Guid.Parse("00000000-0000-0000-0000-000000000203"), Brands[1].Id, "VF 8", VehicleType.Car),
        (Guid.Parse("00000000-0000-0000-0000-000000000204"), Brands[1].Id, "VF 5 Plus", VehicleType.Car),
        (Guid.Parse("00000000-0000-0000-0000-000000000205"), Brands[1].Id, "VF 9", VehicleType.Car),
        (Guid.Parse("00000000-0000-0000-0000-000000000206"), Brands[2].Id, "City", VehicleType.Car),
        (Guid.Parse("00000000-0000-0000-0000-000000000207"), Brands[2].Id, "CR-V", VehicleType.Car),
        (Guid.Parse("00000000-0000-0000-0000-000000000208"), Brands[3].Id, "Accent", VehicleType.Car),
        (Guid.Parse("00000000-0000-0000-0000-000000000209"), Brands[3].Id, "Santa Fe", VehicleType.Car),
        (Guid.Parse("00000000-0000-0000-0000-000000000210"), Brands[4].Id, "Mazda 3", VehicleType.Car),
        (Guid.Parse("00000000-0000-0000-0000-000000000211"), Brands[4].Id, "CX-5", VehicleType.Car),
        (Guid.Parse("00000000-0000-0000-0000-000000000212"), Brands[5].Id, "Carnival", VehicleType.Car),
        (Guid.Parse("00000000-0000-0000-0000-000000000213"), Brands[5].Id, "Seltos", VehicleType.Car),
        (Guid.Parse("00000000-0000-0000-0000-000000000214"), Brands[6].Id, "Xpander", VehicleType.Car),
        (Guid.Parse("00000000-0000-0000-0000-000000000215"), Brands[7].Id, "Everest", VehicleType.Car),
        (Guid.Parse("00000000-0000-0000-0000-000000000216"), Brands[2].Id, "Vision", VehicleType.Motorbike),
        (Guid.Parse("00000000-0000-0000-0000-000000000217"), Brands[2].Id, "Air Blade 160", VehicleType.Motorbike),
        (Guid.Parse("00000000-0000-0000-0000-000000000218"), Brands[2].Id, "SH 160i", VehicleType.Motorbike),
        (Guid.Parse("00000000-0000-0000-0000-000000000219"), Brands[1].Id, "Klara S", VehicleType.Motorbike),
        (Guid.Parse("00000000-0000-0000-0000-000000000220"), Brands[8].Id, "Exciter 155", VehicleType.Motorbike),
        (Guid.Parse("00000000-0000-0000-0000-000000000221"), Brands[8].Id, "NVX 155", VehicleType.Motorbike),
        (Guid.Parse("00000000-0000-0000-0000-000000000222"), Brands[9].Id, "Vespa Sprint", VehicleType.Motorbike),
        (Guid.Parse("00000000-0000-0000-0000-000000000223"), Brands[10].Id, "Raider R150", VehicleType.Motorbike)
    ];

    public static Task SeedAsync(this IApplicationBuilder app) => SeedAsync(app.ApplicationServices);

    internal static async Task SeedAsync(IServiceProvider applicationServices, TimeProvider? clockOverride = null)
    {
        using var scope = applicationServices.CreateScope();
        var services = scope.ServiceProvider;
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("DevelopmentDataSeeder");

        try
        {
            var users = services.GetRequiredService<UsersDbContext>();
            var fleet = services.GetRequiredService<FleetDbContext>();
            var pricing = services.GetRequiredService<PricingDbContext>();
            var search = services.GetRequiredService<SearchDbContext>();
            var bookings = services.GetRequiredService<BookingDbContext>();
            var availability = services.GetRequiredService<AvailabilityDbContext>();
            var payments = services.GetRequiredService<PaymentsDbContext>();
            var handover = services.GetRequiredService<HandoverDbContext>();
            var reviews = services.GetRequiredService<ReviewsDbContext>();
            var support = services.GetRequiredService<SupportDbContext>();
            var notifications = services.GetRequiredService<NotificationsDbContext>();
            var audit = services.GetRequiredService<AuditDbContext>();
            var reporting = services.GetRequiredService<ReportingDbContext>();
            var passwordHasher = services.GetRequiredService<PasswordHasher<object>>();
            var clock = clockOverride ?? services.GetRequiredService<TimeProvider>();
            var imageStorage = services.GetService<IImageStorage>();

            await SeedAdminAsync(users, passwordHasher);
            var owner = await SeedOwnerAsync(users, passwordHasher);
            var customer = await SeedCustomerAsync(users, passwordHasher, clock);
            await SeedAdditionalCustomersAsync(users, passwordHasher, clock);
            await SeedFleetAsync(fleet, pricing, owner.Id.Value, clock, imageStorage);
            var vehicle = await fleet.Vehicles.FirstOrDefaultAsync(item => item.PlateNumber == SeedVehiclePlateNumber)
                ?? await fleet.Vehicles.OrderBy(item => item.PlateNumber).FirstAsync();
            var booking = await SeedBookingAsync(bookings, owner.Id.Value, customer.Id.Value, vehicle.Id.Value, clock);
            var bookingVehicle = booking.VehicleId == vehicle.Id.Value
                ? vehicle
                : await fleet.Vehicles.FirstOrDefaultAsync(item => item.Id == VehicleId.From(booking.VehicleId)) ?? vehicle;
            var completedBooking = await SeedCompletedBookingAsync(bookings, owner.Id.Value, customer.Id.Value, bookingVehicle.Id.Value, clock);
            await SeedAvailabilityAsync(availability, booking, bookingVehicle.Id.Value, clock);
            await SeedPaymentsAsync(payments, bookings, booking, clock);
            await SeedHandoverAsync(handover, booking, bookingVehicle.Id.Value, customer.Id.Value, owner.Id.Value);
            await SeedReviewsAsync(reviews, completedBooking, completedBooking.VehicleId, customer.Id.Value, clock);
            await RebuildSearchProjectionAsync(fleet, pricing, reviews, search, clock);
            await SeedSupportAsync(support, booking, customer.Id.Value, clock);
            await SeedNotificationsAsync(notifications, customer.Id.Value, clock);
            await SeedAuditAsync(audit, owner.Id.Value, booking.Id.Value, clock);
            await SeedReportingAsync(reporting, booking, bookingVehicle);

            logger.LogInformation(
                "Development data seed completed. Admin login: {AdminEmail}; Owner login: {OwnerEmail}; customer login: {CustomerEmail}",
                AdminEmail,
                OwnerEmail,
                CustomerEmail);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Development data seed failed.");
            throw;
        }
    }

    private static async Task SeedAdminAsync(
        UsersDbContext db,
        PasswordHasher<object> passwordHasher)
    {
        if (await db.Users.AnyAsync(user => user.Email == AdminEmail))
            return;

        var result = User.RegisterAdmin(
            AdminEmail,
            "0900000100",
            passwordHasher.HashPassword(new object(), SeedPassword));
        if (result.IsFailure)
            throw new InvalidOperationException($"Could not create seed admin: {result.Error.Message}");

        var admin = result.Value;
        var profileResult = admin.UpdateProfile("Platform Administrator", "District 1, Ho Chi Minh City");
        if (profileResult.IsFailure)
            throw new InvalidOperationException($"Could not create seed admin profile: {profileResult.Error.Message}");

        db.Users.Add(admin);
        await db.SaveChangesAsync();
    }

    private static async Task<User> SeedOwnerAsync(
        UsersDbContext db,
        PasswordHasher<object> passwordHasher)
    {
        var owner = await db.Users
            .FirstOrDefaultAsync(user => user.Email == OwnerEmail);

        if (owner is null)
        {
            var result = User.Register(
                OwnerEmail,
                "0900000101",
                passwordHasher.HashPassword(new object(), SeedPassword));
            if (result.IsFailure)
                throw new InvalidOperationException($"Could not create seed owner: {result.Error.Message}");

            owner = result.Value;
            var profileResult = owner.UpdateProfile("Seed Vehicle Owner", "1 Nguyen Hue, Ho Chi Minh City");
            if (profileResult.IsFailure)
                throw new InvalidOperationException($"Could not create seed owner profile: {profileResult.Error.Message}");

            var onboardingResult = owner.SubmitOwnerOnboarding("SEED-OWNER-001");
            if (onboardingResult.IsFailure)
                throw new InvalidOperationException($"Could not onboard seed owner: {onboardingResult.Error.Message}");

            var approvalResult = owner.ApproveOwner(AdminId);
            if (approvalResult.IsFailure)
                throw new InvalidOperationException($"Could not approve seed owner: {approvalResult.Error.Message}");

            owner.VerifyDocumentByTypeMock(DocumentType.CCCD, "mock/cccd/seed-owner.jpg");
            owner.VerifyDocumentByTypeMock(DocumentType.GPLX, "mock/gplx/seed-owner-b2.jpg", LicenseClass.B2);
            owner.VerifyDocumentByTypeMock(DocumentType.GPLX, "mock/gplx/seed-owner-a1.jpg", LicenseClass.A1);

            db.Users.Add(owner);
            await db.SaveChangesAsync();
        }
        else if (!owner.IsIdVerified || !owner.IsDriverLicenseVerified)
        {
            if (!owner.IsIdVerified)
                owner.VerifyDocumentByTypeMock(DocumentType.CCCD, "mock/cccd/seed-owner.jpg");
            if (!owner.IsDriverLicenseVerified)
            {
                owner.VerifyDocumentByTypeMock(DocumentType.GPLX, "mock/gplx/seed-owner-b2.jpg", LicenseClass.B2);
                owner.VerifyDocumentByTypeMock(DocumentType.GPLX, "mock/gplx/seed-owner-a1.jpg", LicenseClass.A1);
            }

            await db.SaveChangesAsync();
        }

        return owner;
    }

    private static async Task<User> SeedCustomerAsync(
        UsersDbContext db,
        PasswordHasher<object> passwordHasher,
        TimeProvider clock)
    {
        var existing = await db.Users.FirstOrDefaultAsync(user => user.Email == CustomerEmail);
        if (existing is not null)
        {
            VerifySeedCustomerEmail(existing, clock);
            await db.SaveChangesAsync();
            return existing;
        }

        var result = User.Register(
            CustomerEmail,
            "0900000102",
            passwordHasher.HashPassword(new object(), SeedPassword));
        if (result.IsFailure)
            throw new InvalidOperationException($"Could not create seed customer: {result.Error.Message}");

        var customer = result.Value;
        var profileResult = customer.UpdateProfile("Seed Customer", "2 Le Loi, Ho Chi Minh City");
        if (profileResult.IsFailure)
            throw new InvalidOperationException($"Could not create seed customer profile: {profileResult.Error.Message}");

        VerifySeedCustomerEmail(customer, clock);
        db.Users.Add(customer);
        await db.SaveChangesAsync();
        return customer;
    }

    private static async Task SeedAdditionalCustomersAsync(
        UsersDbContext db,
        PasswordHasher<object> passwordHasher,
        TimeProvider clock)
    {
        foreach (var seed in AdditionalCustomers)
        {
            var existing = await db.Users.FirstOrDefaultAsync(user => user.Email == seed.Email);
            if (existing is not null)
            {
                VerifySeedCustomerEmail(existing, clock);
                continue;
            }

            var result = User.Register(
                seed.Email,
                seed.Phone,
                passwordHasher.HashPassword(new object(), SeedPassword));
            if (result.IsFailure)
                throw new InvalidOperationException($"Could not create seed customer {seed.Email}: {result.Error.Message}");

            var customer = result.Value;
            var profileResult = customer.UpdateProfile(seed.Name, seed.Address);
            if (profileResult.IsFailure)
                throw new InvalidOperationException($"Could not create seed customer profile {seed.Email}: {profileResult.Error.Message}");

            VerifySeedCustomerEmail(customer, clock);
            SeedCustomerDocument(customer, DocumentType.CCCD, seed.IdStatus);
            SeedCustomerDocument(customer, DocumentType.GPLX, seed.DriverLicenseStatus);
            db.Users.Add(customer);
        }

        await db.SaveChangesAsync();
    }

    private static void VerifySeedCustomerEmail(User customer, TimeProvider clock)
    {
        var result = customer.MarkEmailVerified(clock.GetUtcNow());
        if (result.IsFailure)
            throw new InvalidOperationException($"Could not verify seed customer email {customer.Email}: {result.Error.Message}");
    }

    private static void SeedCustomerDocument(
        User customer,
        DocumentType type,
        DocumentVerificationStatus? status)
    {
        if (status is null)
            return;

        if (type == DocumentType.GPLX && status.Value == DocumentVerificationStatus.Verified)
        {
            var b2Result = customer.VerifyDocumentByTypeMock(
                DocumentType.GPLX,
                $"mock/gplx/seed/{customer.Id.Value:N}-b2.jpg",
                LicenseClass.B2);
            if (b2Result.IsFailure)
                throw new InvalidOperationException($"Could not create seed customer GPLX B2 document: {b2Result.Error.Message}");

            var a1Result = customer.VerifyDocumentByTypeMock(
                DocumentType.GPLX,
                $"mock/gplx/seed/{customer.Id.Value:N}-a1.jpg",
                LicenseClass.A1);
            if (a1Result.IsFailure)
                throw new InvalidOperationException($"Could not create seed customer GPLX A1 document: {a1Result.Error.Message}");

            return;
        }

        var storageKey = $"mock/{type.ToString().ToLowerInvariant()}/seed/{customer.Id.Value:N}.jpg";
        var result = status.Value switch
        {
            DocumentVerificationStatus.Pending => customer.AddIdentityDocument(type, storageKey),
            DocumentVerificationStatus.Verified => customer.VerifyDocumentByTypeMock(type, storageKey),
            _ => throw new InvalidOperationException($"Unsupported seed document status: {status}")
        };

        if (result.IsFailure)
            throw new InvalidOperationException($"Could not create seed customer {type} document: {result.Error.Message}");
    }

    private static async Task<Booking> SeedBookingAsync(
        BookingDbContext db,
        Guid ownerId,
        Guid customerId,
        Guid vehicleId,
        TimeProvider clock)
    {
        var existing = await db.Bookings
            .Include(item => item.LineItems)
            .FirstOrDefaultAsync(item => item.Id == BookingId.From(SeedBookingId));
        if (existing is not null)
            return existing;

        var now = clock.GetUtcNow();
        var period = new DateTimeRange(now.AddDays(2), now.AddDays(5));
        CancellationRefundTierInput[] policyTiers =
        [
            new(48, 100m),
            new(24, 70m),
            new(0, 0m)
        ];

        var result = Booking.Request(
            customerId,
            ownerId,
            vehicleId,
            period,
            "Seed pickup - District 1",
            Money.Of(1_950_000),
            null,
            Money.Of(2_000_000),
            policyTiers,
            now,
            BookingId.From(SeedBookingId),
            purpose: RentalPurpose.FamilyTrip,
            purposeNote: "Seed weekend family trip");
        if (result.IsFailure)
            throw new InvalidOperationException($"Could not create seed booking: {result.Error.Message}");

        var booking = result.Value;
        var approvalResult = booking.Approve(ownerId, now);
        if (approvalResult.IsFailure)
            throw new InvalidOperationException($"Could not approve seed booking: {approvalResult.Error.Message}");

        db.Bookings.Add(booking);
        await db.SaveChangesAsync();
        return booking;
    }

    private static async Task<Booking> SeedCompletedBookingAsync(
        BookingDbContext db,
        Guid ownerId,
        Guid customerId,
        Guid vehicleId,
        TimeProvider clock)
    {
        var existing = await db.Bookings.FirstOrDefaultAsync(item => item.Id == BookingId.From(SeedCompletedBookingId));
        if (existing is not null)
            return existing;

        var now = clock.GetUtcNow();
        var requestTime = now.AddDays(-7);
        var period = new DateTimeRange(now.AddDays(-5), now.AddDays(-2));
        CancellationRefundTierInput[] policyTiers =
        [
            new(48, 100m),
            new(24, 50m),
            new(0, 0m)
        ];

        var result = Booking.Request(
            customerId,
            ownerId,
            vehicleId,
            period,
            "Seed pickup - District 1",
            Money.Of(1_950_000),
            null,
            Money.Of(2_000_000),
            policyTiers,
            requestTime,
            BookingId.From(SeedCompletedBookingId),
            purpose: RentalPurpose.Personal,
            purposeNote: "Seed completed trip for review");
        if (result.IsFailure)
            throw new InvalidOperationException($"Could not create seed completed booking: {result.Error.Message}");

        var booking = result.Value;
        var approvalResult = booking.Approve(ownerId, requestTime.AddMinutes(30));
        if (approvalResult.IsFailure)
            throw new InvalidOperationException($"Could not approve seed completed booking: {approvalResult.Error.Message}");

        var paidResult = booking.MarkPaid(Guid.CreateVersion7(), requestTime.AddHours(1));
        if (paidResult.IsFailure)
            throw new InvalidOperationException($"Could not mark seed completed booking paid: {paidResult.Error.Message}");

        var startResult = booking.StartTrip(period.Start);
        if (startResult.IsFailure)
            throw new InvalidOperationException($"Could not start seed completed booking: {startResult.Error.Message}");

        var completeResult = booking.CompleteTrip(period.End);
        if (completeResult.IsFailure)
            throw new InvalidOperationException($"Could not complete seed completed booking: {completeResult.Error.Message}");

        db.Bookings.Add(booking);
        await db.SaveChangesAsync();
        return booking;
    }

    private static async Task SeedAvailabilityAsync(
        AvailabilityDbContext db,
        Booking booking,
        Guid vehicleId,
        TimeProvider clock)
    {
        var calendar = await db.VehicleCalendars
            .Include(item => item.Entries)
            .FirstOrDefaultAsync(item => item.Id == vehicleId);
        if (calendar is not null)
            return;

        var now = clock.GetUtcNow();
        var seedTimestamp = booking.StartTime > now
            ? now
            : booking.CreatedAt < booking.StartTime
                ? booking.CreatedAt
                : booking.StartTime.AddHours(-1);

        var calendarResult = VehicleCalendar.Create(vehicleId, seedTimestamp);
        if (calendarResult.IsFailure)
            throw new InvalidOperationException($"Could not create seed availability calendar: {calendarResult.Error.Message}");
        calendar = calendarResult.Value;
        var result = calendar.PlaceHold(
            booking.Id.Value,
            new DateTimeRange(booking.StartTime, booking.EndTime),
            TimeSpan.FromHours(12),
            seedTimestamp);
        if (result.IsFailure)
            throw new InvalidOperationException($"Could not create seed availability: {result.Error.Message}");
        result = calendar.ConfirmHold(booking.Id.Value, seedTimestamp);
        if (result.IsFailure)
            throw new InvalidOperationException($"Could not confirm seed availability: {result.Error.Message}");

        db.VehicleCalendars.Add(calendar);
        await db.SaveChangesAsync();
    }

    private static async Task SeedPaymentsAsync(
        PaymentsDbContext db,
        BookingDbContext bookingDb,
        Booking booking,
        TimeProvider clock)
    {
        if (await db.Payments.AnyAsync(item => item.BookingId == booking.Id.Value))
            return;

        var now = clock.GetUtcNow();
        var paymentResult = Payment.CreatePending(
            booking.Id.Value, Money.Of(3_950_000), Money.Of(2_000_000), now);
        if (paymentResult.IsFailure)
            throw new InvalidOperationException($"Could not create seed payment: {paymentResult.Error.Message}");

        var payment = paymentResult.Value;
        var methodResult = payment.SetPaymentMethod(PaymentMethod.Transfer);
        if (methodResult.IsFailure)
            throw new InvalidOperationException($"Could not set seed payment method: {methodResult.Error.Message}");
        var successResult = payment.MarkSuccess("SEED-TXN-001", now);
        if (successResult.IsFailure)
            throw new InvalidOperationException($"Could not complete seed payment: {successResult.Error.Message}");

        db.Payments.Add(payment);
        var depositResult = Deposit.Hold(booking.Id.Value, Money.Of(2_000_000), now);
        if (depositResult.IsFailure)
            throw new InvalidOperationException($"Could not create seed deposit: {depositResult.Error.Message}");

        db.Deposits.Add(depositResult.Value);
        await db.SaveChangesAsync();
        if (booking.Status == BookingStatus.Confirmed)
        {
            var markPaidAt = booking.PaymentDeadline.HasValue && now >= booking.PaymentDeadline.Value
                ? booking.CreatedAt
                : now;
            var bookingResult = booking.MarkPaid(payment.Id.Value, markPaidAt);
            if (bookingResult.IsFailure)
                throw new InvalidOperationException($"Could not mark seed booking paid: {bookingResult.Error.Message}");
            await bookingDb.SaveChangesAsync();
        }
    }

    private static async Task SeedHandoverAsync(
        HandoverDbContext db,
        Booking booking,
        Guid vehicleId,
        Guid customerId,
        Guid ownerId)
    {
        if (await db.HandoverContexts.AnyAsync(item => item.BookingId == booking.Id.Value))
            return;

        db.HandoverContexts.Add(new HandoverContext(
            booking.Id.Value, vehicleId, customerId, ownerId, booking.StartTime, booking.EndTime));
        await db.SaveChangesAsync();
    }

    private static async Task SeedReviewsAsync(
        ReviewsDbContext db,
        Booking booking,
        Guid vehicleId,
        Guid customerId,
        TimeProvider clock)
    {
        if (await db.ReviewableBookings.AnyAsync(item => item.BookingId == booking.Id.Value))
            return;

        var now = clock.GetUtcNow();
        var reviewable = new ReviewableBooking(
            booking.Id.Value, vehicleId, customerId, now.AddDays(-1));
        var reviewResult = Review.Create(
            reviewable, customerId, 5, "Seed review: smooth pickup and clean vehicle.", now);
        if (reviewResult.IsFailure)
            throw new InvalidOperationException($"Could not create seed review: {reviewResult.Error.Message}");

        var summary = await db.RatingSummaries
            .FirstOrDefaultAsync(item => item.Id == vehicleId);
        if (summary is null)
        {
            summary = RatingSummary.Create(vehicleId);
            db.RatingSummaries.Add(summary);
        }

        summary.AddRating(reviewResult.Value.Rating);
        db.ReviewableBookings.Add(reviewable);
        db.Reviews.Add(reviewResult.Value);
        await db.SaveChangesAsync();
    }

    private static async Task SeedSupportAsync(
        SupportDbContext db,
        Booking booking,
        Guid customerId,
        TimeProvider clock)
    {
        if (await db.SupportTickets.AnyAsync(item => item.BookingId == booking.Id.Value))
            return;

        var result = SupportTicket.Open(
            booking.Id.Value,
            customerId,
            "Seed support ticket for the sample booking.",
            null,
            clock.GetUtcNow());
        if (result.IsFailure)
            throw new InvalidOperationException($"Could not create seed support ticket: {result.Error.Message}");

        db.SupportTickets.Add(result.Value);
        await db.SaveChangesAsync();
    }

    private static async Task SeedNotificationsAsync(NotificationsDbContext db, Guid customerId, TimeProvider clock)
    {
        if (await db.Notifications.AnyAsync(item => item.DedupKey == "seed.booking.confirmed"))
            return;

        var result = Notification.Create(
            customerId,
            NotificationType.Email,
            """{"message":"Your seed booking has been confirmed."}""",
            "seed.booking.confirmed",
            clock.GetUtcNow());
        if (result.IsFailure)
            throw new InvalidOperationException($"Could not create seed notification: {result.Error.Message}");

        db.Notifications.Add(result.Value);
        await db.SaveChangesAsync();
    }

    private static async Task SeedAuditAsync(AuditDbContext db, Guid actorId, Guid bookingId, TimeProvider clock)
    {
        if (await db.AuditLogEntries.AnyAsync(item => item.EntityId == bookingId.ToString()))
            return;

        var result = AuditLogEntry.Record(
            Guid.NewGuid(),
            clock.GetUtcNow(),
            actorId,
            "127.0.0.1",
            "SeedBookingCreated",
            "Booking",
            bookingId.ToString(),
            null,
            """{"source":"development-seed"}""");
        if (result.IsFailure)
            throw new InvalidOperationException($"Could not create seed audit entry: {result.Error.Message}");

        db.AuditLogEntries.Add(result.Value);
        await db.SaveChangesAsync();
    }

    private static async Task SeedReportingAsync(
        ReportingDbContext db,
        Booking booking,
        Vehicle vehicle)
    {
        var changed = false;
        var date = DailyBookingStats.ToBucketDate(booking.CreatedAt);
        if (!await db.DailyBookingStats.AnyAsync(item => item.Id == date))
        {
            var stats = DailyBookingStats.Create(date);
            stats.ApplyBookingRequested(booking.CreatedAt);
            stats.ApplyPaymentSucceeded(1_950_000m, booking.CreatedAt);
            db.DailyBookingStats.Add(stats);
            changed = true;
        }

        if (!await db.BookingReportProjections.AnyAsync(item => item.Id == booking.Id.Value))
        {
            var brandName = Brands.FirstOrDefault(b => b.Id == vehicle.BrandId).Name ?? string.Empty;
            var modelName = Models.FirstOrDefault(m => m.Id == vehicle.ModelId).Name ?? string.Empty;
            var vehicleModel = $"{brandName} {modelName}".Trim();

            var projection = BookingReportProjection.Create(
                booking.Id.Value,
                booking.OwnerId,
                booking.VehicleId,
                vehicle.PlateNumber,
                vehicleModel,
                booking.StartTime,
                booking.EndTime,
                1_950_000m,
                booking.CreatedAt);
            projection.MarkConfirmed();
            projection.RecordPayment(1_950_000m, booking.UpdatedAt);

            db.BookingReportProjections.Add(projection);
            changed = true;
        }

        if (changed)
            await db.SaveChangesAsync();
    }

    private static async Task SeedFleetAsync(
        FleetDbContext fleet,
        PricingDbContext pricing,
        Guid ownerId,
        TimeProvider clock,
        IImageStorage? imageStorage)
    {
        foreach (var brand in Brands)
        {
            if (!await fleet.VehicleBrands.AnyAsync(item => item.Id == brand.Id))
            {
                var result = VehicleBrand.Create(brand.Id, brand.Name);
                if (result.IsFailure)
                    throw new InvalidOperationException(result.Error.Message);
                fleet.VehicleBrands.Add(result.Value);
            }
        }

        foreach (var model in Models)
        {
            if (!await fleet.VehicleModels.AnyAsync(item => item.Id == model.Id))
            {
                var result = VehicleModel.Create(model.Id, model.BrandId, model.Name, model.VehicleType);
                if (result.IsFailure)
                    throw new InvalidOperationException(result.Error.Message);
                fleet.VehicleModels.Add(result.Value);
            }
        }

        await fleet.SaveChangesAsync();

        await SeedVehicleAsync(
            fleet,
            pricing,
            ownerId,
            SeedVehiclePlateNumber,
            Brands[0].Id,
            Models[0].Id,
            TransmissionType.Auto,
            5,
            new GeoPoint(10.7769, 106.7009),
            "1 Nguyen Hue, District 1, Ho Chi Minh City",
            550_000,
            650_000,
            clock);

        await SeedVehicleAsync(
            fleet,
            pricing,
            ownerId,
            "51A-100.02",
            Brands[0].Id,
            Models[1].Id,
            TransmissionType.Auto,
            5,
            new GeoPoint(10.7829, 106.6997),
            "15 Le Thanh Ton, District 1, Ho Chi Minh City",
            900_000,
            1_050_000,
            clock);

        await SeedVehicleAsync(
            fleet,
            pricing,
            ownerId,
            "51A-100.03",
            Brands[1].Id,
            Models[2].Id,
            TransmissionType.Auto,
            5,
            new GeoPoint(10.8014, 106.6522),
            "208 Nguyen Van Cu, District 5, Ho Chi Minh City",
            1_200_000,
            1_400_000,
            clock);

        await SeedVehicleAsync(
            fleet,
            pricing,
            ownerId,
            "51A-100.04",
            Brands[1].Id,
            Models[3].Id,
            TransmissionType.Auto,
            5,
            new GeoPoint(10.8041, 106.7368),
            "45 Thao Dien, Thu Duc City, Ho Chi Minh City",
            600_000,
            700_000,
            clock);

        await SeedVehicleAsync(
            fleet,
            pricing,
            ownerId,
            "51A-100.05",
            Brands[1].Id,
            Models[4].Id,
            TransmissionType.Auto,
            7,
            new GeoPoint(10.7294, 106.7196),
            "101 Ton Dat Tien, District 7, Ho Chi Minh City",
            2_000_000,
            2_400_000,
            clock);

        await SeedVehicleAsync(
            fleet,
            pricing,
            ownerId,
            "51A-100.06",
            Brands[2].Id,
            Models[5].Id,
            TransmissionType.Manual,
            5,
            new GeoPoint(10.8142, 106.6664),
            "20 Truong Son, Tan Binh, Ho Chi Minh City",
            500_000,
            600_000,
            clock);

        await SeedVehicleAsync(
            fleet,
            pricing,
            ownerId,
            "51A-100.07",
            Brands[2].Id,
            Models[6].Id,
            TransmissionType.Auto,
            7,
            new GeoPoint(10.7845, 106.6961),
            "120 Hai Ba Trung, District 3, Ho Chi Minh City",
            1_100_000,
            1_300_000,
            clock);

        await SeedVehicleAsync(
            fleet,
            pricing,
            ownerId,
            "51A-100.08",
            Brands[3].Id,
            Models[7].Id,
            TransmissionType.Manual,
            5,
            new GeoPoint(10.8018, 106.6548),
            "88 Cong Hoa, Tan Binh, Ho Chi Minh City",
            500_000,
            600_000,
            clock);

        await SeedVehicleAsync(
            fleet,
            pricing,
            ownerId,
            "51A-100.09",
            Brands[3].Id,
            Models[8].Id,
            TransmissionType.Auto,
            7,
            new GeoPoint(10.7788, 106.6912),
            "24 Vo Van Tan, District 3, Ho Chi Minh City",
            1_350_000,
            1_550_000,
            clock);

        await SeedVehicleAsync(
            fleet,
            pricing,
            ownerId,
            "51A-100.10",
            Brands[4].Id,
            Models[10].Id,
            TransmissionType.Auto,
            5,
            new GeoPoint(10.8012, 106.7420),
            "105 Song Hanh, Thu Duc City, Ho Chi Minh City",
            950_000,
            1_150_000,
            clock);

        await SeedVehicleAsync(
            fleet,
            pricing,
            ownerId,
            "51A-100.11",
            Brands[6].Id,
            Models[13].Id,
            TransmissionType.Auto,
            7,
            new GeoPoint(10.7410, 106.7085),
            "30 Nguyen Thi Thap, District 7, Ho Chi Minh City",
            800_000,
            950_000,
            clock);

        await SeedVehicleAsync(
            fleet,
            pricing,
            ownerId,
            "51A-100.12",
            Brands[5].Id,
            Models[11].Id,
            TransmissionType.Auto,
            7,
            new GeoPoint(10.7885, 106.7092),
            "2 Nguyen Huu Canh, Binh Thanh, Ho Chi Minh City",
            1_800_000,
            2_100_000,
            clock);

        await SeedVehicleAsync(
            fleet,
            pricing,
            ownerId,
            "59P1-100.01",
            Brands[2].Id,
            Models[15].Id,
            TransmissionType.Auto,
            2,
            new GeoPoint(10.7769, 106.7009),
            "10 Dong Khoi, District 1, Ho Chi Minh City",
            120_000,
            150_000,
            clock,
            VehicleType.Motorbike,
            depositAmount: 500_000,
            kmLimit: 150,
            hourlyRate: 25_000);

        await SeedVehicleAsync(
            fleet,
            pricing,
            ownerId,
            "59P1-100.02",
            Brands[2].Id,
            Models[16].Id,
            TransmissionType.Auto,
            2,
            new GeoPoint(10.7820, 106.6950),
            "55 Pasteur, District 3, Ho Chi Minh City",
            160_000,
            200_000,
            clock,
            VehicleType.Motorbike,
            depositAmount: 800_000,
            kmLimit: 180,
            hourlyRate: 30_000);

        await SeedVehicleAsync(
            fleet,
            pricing,
            ownerId,
            "59P1-100.03",
            Brands[8].Id,
            Models[19].Id,
            TransmissionType.Manual,
            2,
            new GeoPoint(10.8020, 106.6530),
            "112 Hoang Van Thu, Phu Nhuan, Ho Chi Minh City",
            180_000,
            220_000,
            clock,
            VehicleType.Motorbike,
            depositAmount: 1_000_000,
            kmLimit: 200,
            hourlyRate: 35_000);

        await SeedVehicleAsync(
            fleet,
            pricing,
            ownerId,
            "59P1-100.04",
            Brands[1].Id,
            Models[18].Id,
            TransmissionType.Auto,
            2,
            new GeoPoint(10.8041, 106.7368),
            "48 Xuan Thuy, Thu Duc City, Ho Chi Minh City",
            140_000,
            170_000,
            clock,
            VehicleType.Motorbike,
            depositAmount: 500_000,
            kmLimit: 150,
            hourlyRate: 25_000);

        await SeedVehicleAsync(
            fleet,
            pricing,
            ownerId,
            "59P1-100.05",
            Brands[9].Id,
            Models[21].Id,
            TransmissionType.Auto,
            2,
            new GeoPoint(10.7745, 106.6980),
            "88 Le Loi, District 1, Ho Chi Minh City",
            250_000,
            300_000,
            clock,
            VehicleType.Motorbike,
            depositAmount: 1_500_000,
            kmLimit: 180,
            hourlyRate: 45_000);

        if (imageStorage is InMemoryImageStorage inMemoryStorage)
        {
            var seededImages = await fleet.Vehicles
                .AsNoTracking()
                .Include(v => v.Images)
                .SelectMany(v => v.Images.Select(i => i.StorageKey))
                .Where(k => k.StartsWith("seed/"))
                .ToListAsync();
            foreach (var key in seededImages)
            {
                inMemoryStorage.SeedIfMissing(key, MinimalJpegBytes, "image/jpeg", StorageVisibility.Public);
            }
        }
    }

    private static async Task RebuildSearchProjectionAsync(
        FleetDbContext fleet,
        PricingDbContext pricing,
        ReviewsDbContext reviews,
        SearchDbContext search,
        TimeProvider clock)
    {
        var vehicles = await fleet.Vehicles
            .AsNoTracking()
            .Where(vehicle => vehicle.Status == VehicleStatus.Published && !vehicle.HiddenByAdmin)
            .ToListAsync();
        var brandNames = await fleet.VehicleBrands
            .AsNoTracking()
            .ToDictionaryAsync(brand => brand.Id, brand => brand.Name);
        var modelNames = await fleet.VehicleModels
            .AsNoTracking()
            .ToDictionaryAsync(model => model.Id, model => model.Name);
        var pricingPlans = await pricing.PricingPlans
            .AsNoTracking()
            .ToDictionaryAsync(plan => plan.VehicleId);
        var ratingSummaries = await reviews.RatingSummaries
            .AsNoTracking()
            .ToDictionaryAsync(summary => summary.VehicleId);

        foreach (var vehicle in vehicles)
        {
            if (!pricingPlans.TryGetValue(vehicle.Id.Value, out var plan))
                continue;

            var document = await search.VehicleSearchDocuments
                .SingleOrDefaultAsync(item => item.Id == vehicle.Id.Value);
            if (document is null)
            {
                document = VehicleSearchDocument.Create(vehicle.Id.Value);
                search.VehicleSearchDocuments.Add(document);
            }

            var now = clock.GetUtcNow();
            document.ApplyPublished(
                brandNames[vehicle.BrandId],
                modelNames[vehicle.ModelId],
                vehicle.Seats,
                vehicle.Transmission.ToString(),
                vehicle.Location,
                vehicle.Address,
                now,
                vehicle.VehicleType.ToString());
            var dailyMin = Math.Min(plan.WeekdayRate.Amount, plan.WeekendRate.Amount);
            var effectiveMin = plan.HourlyRate is not null
                ? Math.Min(dailyMin, plan.HourlyRate.Amount <= long.MaxValue / 24 ? plan.HourlyRate.Amount * 24 : dailyMin)
                : dailyMin;
            document.ApplyPrice(effectiveMin, now);

            if (ratingSummaries.TryGetValue(vehicle.Id.Value, out var summary))
            {
                document.ApplyRating(summary.AverageRating, summary.TotalReviews, now);
            }
        }

        await search.SaveChangesAsync();
    }

    private static async Task SeedVehicleAsync(
        FleetDbContext fleet,
        PricingDbContext pricing,
        Guid ownerId,
        string plateNumber,
        Guid brandId,
        Guid modelId,
        TransmissionType transmission,
        int seats,
        GeoPoint location,
        string address,
        long weekdayRate,
        long weekendRate,
        TimeProvider clock,
        VehicleType vehicleType = VehicleType.Car,
        long depositAmount = 2_000_000,
        int kmLimit = 300,
        long? hourlyRate = 80_000)
    {
        var vehicle = await fleet.Vehicles.FirstOrDefaultAsync(item => item.PlateNumber == plateNumber);
        if (vehicle is null)
        {
            var result = Vehicle.Create(
                ownerId,
                plateNumber,
                brandId,
                modelId,
                transmission,
                seats,
                location,
                address,
                vehicleType);
            if (result.IsFailure)
                throw new InvalidOperationException($"Could not create seed vehicle {plateNumber}: {result.Error.Message}");

            vehicle = result.Value;
            string[] imageKeys =
            [
                $"seed/{plateNumber}/front.jpg",
                $"seed/{plateNumber}/interior.jpg",
                $"seed/{plateNumber}/rear.jpg"
            ];
            foreach (var imageKey in imageKeys)
            {
                vehicle.AddImage(imageKey);
            }

            var submitResult = vehicle.SubmitForApproval();
            if (submitResult.IsFailure)
                throw new InvalidOperationException($"Could not submit seed vehicle {plateNumber}: {submitResult.Error.Message}");

            var approveResult = vehicle.Approve(AdminId, clock.GetUtcNow());
            if (approveResult.IsFailure)
                throw new InvalidOperationException($"Could not approve seed vehicle {plateNumber}: {approveResult.Error.Message}");

            fleet.Vehicles.Add(vehicle);
            await fleet.SaveChangesAsync();
        }

        if (!await pricing.PricingPlans.AnyAsync(plan => plan.VehicleId == vehicle.Id.Value))
        {
            var result = PricingPlan.Create(
                vehicle.Id.Value,
                Money.Of(weekdayRate),
                Money.Of(weekendRate),
                Money.Of(depositAmount),
                kmLimit,
                clock.GetUtcNow(),
                hourlyRate.HasValue ? Money.Of(hourlyRate.Value) : null);
            if (result.IsFailure)
                throw new InvalidOperationException($"Could not create pricing for seed vehicle {plateNumber}: {result.Error.Message}");

            pricing.PricingPlans.Add(result.Value);
            await pricing.SaveChangesAsync();
        }
    }
}
