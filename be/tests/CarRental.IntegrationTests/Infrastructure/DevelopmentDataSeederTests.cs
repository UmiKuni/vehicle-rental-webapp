using CarRental.Api.Extensions;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.IntegrationTests.Fixtures;
using CarRental.Modules.Availability.Contracts.Enums;
using CarRental.Modules.Availability.Data;
using CarRental.Modules.Fleet.Contracts.Enums;
using CarRental.Modules.Fleet.Data;
using CarRental.Modules.Fleet.Entities;
using CarRental.Modules.Users.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.IntegrationTests.Infrastructure;

public class DevelopmentDataSeederTests(CarRentalApiFactory factory) : IntegrationTestBase(factory)
{
    private const string SeedOwnerEmail = "owner.seed@example.com";
    private static readonly string[] SeedCustomerEmails =
    [
        "customer.seed@example.com",
        "customer.verified.seed@example.com",
        "customer.id-verified.seed@example.com",
        "customer.license-verified.seed@example.com",
        "customer.documents-pending.seed@example.com",
        "customer.unverified.seed@example.com"
    ];
    private const string SeedVehiclePlate = "51A-100.01";
    private const string EarlierAlphabeticalPlate = "29A-000.01";
    private static readonly Guid AdminId = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid SeedBookingId = Guid.Parse("00000000-0000-0000-0000-000000000301");

    [Fact]
    public async Task SeedAsync_VerifiesAllSeedCustomerEmailsAndRepairsExistingCustomers()
    {
        await DevelopmentDataSeeder.SeedAsync(Factory.Services);

        using (var scope = CreateScope())
        {
            var usersDb = scope.ServiceProvider.GetRequiredService<UsersDbContext>();
            var seededCustomers = await usersDb.Users
                .Where(user => SeedCustomerEmails.Contains(user.Email))
                .ToListAsync();

            seededCustomers.Should().HaveCount(SeedCustomerEmails.Length);
            seededCustomers.Should().OnlyContain(user =>
                user.EmailVerified && user.EmailVerifiedAt.HasValue);

            await usersDb.Database.ExecuteSqlRawAsync(
                "UPDATE users.users SET email_verified = FALSE, email_verified_at = NULL WHERE email = {0}",
                "customer.unverified.seed@example.com");
        }

        await DevelopmentDataSeeder.SeedAsync(Factory.Services);

        using (var scope = CreateScope())
        {
            var usersDb = scope.ServiceProvider.GetRequiredService<UsersDbContext>();
            var seededCustomers = await usersDb.Users
                .Where(user => SeedCustomerEmails.Contains(user.Email))
                .ToListAsync();

            seededCustomers.Should().OnlyContain(user =>
                user.EmailVerified && user.EmailVerifiedAt.HasValue);
        }
    }

    [Fact]
    public async Task SeedAsync_WhenEarlierAlphabeticalVehicleExistsAndTimeAdvancesPastSeedBooking_SucceedsIdempotently()
    {
        var startTime = new DateTimeOffset(2026, 12, 18, 2, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(startTime);

        await DevelopmentDataSeeder.SeedAsync(Factory.Services, clock);

        Guid earlierVehicleId;
        Guid seedVehicleId;
        using (var scope = CreateScope())
        {
            var usersDb = scope.ServiceProvider.GetRequiredService<UsersDbContext>();
            var fleetDb = scope.ServiceProvider.GetRequiredService<FleetDbContext>();

            var owner = await usersDb.Users.FirstAsync(u => u.Email == SeedOwnerEmail);
            var seedVehicle = await fleetDb.Vehicles.FirstAsync(v => v.PlateNumber == SeedVehiclePlate);
            seedVehicleId = seedVehicle.Id.Value;

            var createResult = Vehicle.Create(
                owner.Id.Value,
                EarlierAlphabeticalPlate,
                seedVehicle.BrandId,
                seedVehicle.ModelId,
                TransmissionType.Auto,
                5,
                new GeoPoint(21.0285, 105.8542),
                "1 Hoan Kiem, Hanoi",
                VehicleType.Car);
            createResult.IsSuccess.Should().BeTrue();

            var earlierVehicle = createResult.Value;
            earlierVehicle.AddImage("test/front.jpg");
            earlierVehicle.AddImage("test/interior.jpg");
            earlierVehicle.AddImage("test/rear.jpg");
            earlierVehicle.SubmitForApproval().IsSuccess.Should().BeTrue();
            earlierVehicle.Approve(AdminId, startTime).IsSuccess.Should().BeTrue();

            fleetDb.Vehicles.Add(earlierVehicle);
            await fleetDb.SaveChangesAsync();
            earlierVehicleId = earlierVehicle.Id.Value;
        }

        clock.Advance(TimeSpan.FromDays(5));

        var act = async () => await DevelopmentDataSeeder.SeedAsync(Factory.Services, clock);
        await act.Should().NotThrowAsync();

        using (var scope = CreateScope())
        {
            var availabilityDb = scope.ServiceProvider.GetRequiredService<AvailabilityDbContext>();

            var earlierCalendar = await availabilityDb.VehicleCalendars
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == earlierVehicleId);
            earlierCalendar.Should().BeNull();

            var seedCalendar = await availabilityDb.VehicleCalendars
                .AsNoTracking()
                .Include(c => c.Entries)
                .FirstOrDefaultAsync(c => c.Id == seedVehicleId);
            seedCalendar.Should().NotBeNull();
            seedCalendar!.Entries.Should().ContainSingle(e =>
                e.BookingId == SeedBookingId && e.Type == CalendarEntryType.Booked);
        }
    }

    [Fact]
    public async Task SeedAsync_WhenSeedBookingIsInPastAndCalendarMissing_RecreatesConfirmedCalendarWithoutThrowing()
    {
        var startTime = new DateTimeOffset(2026, 12, 18, 2, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(startTime);

        await DevelopmentDataSeeder.SeedAsync(Factory.Services, clock);

        Guid seedVehicleId;
        using (var scope = CreateScope())
        {
            var fleetDb = scope.ServiceProvider.GetRequiredService<FleetDbContext>();
            var availabilityDb = scope.ServiceProvider.GetRequiredService<AvailabilityDbContext>();

            var seedVehicle = await fleetDb.Vehicles.FirstAsync(v => v.PlateNumber == SeedVehiclePlate);
            seedVehicleId = seedVehicle.Id.Value;

            var existingCalendar = await availabilityDb.VehicleCalendars
                .Include(c => c.Entries)
                .FirstAsync(c => c.Id == seedVehicleId);
            availabilityDb.VehicleCalendars.Remove(existingCalendar);
            await availabilityDb.SaveChangesAsync();
        }

        clock.Advance(TimeSpan.FromDays(5));

        var act = async () => await DevelopmentDataSeeder.SeedAsync(Factory.Services, clock);
        await act.Should().NotThrowAsync();

        using (var scope = CreateScope())
        {
            var availabilityDb = scope.ServiceProvider.GetRequiredService<AvailabilityDbContext>();

            var recreatedCalendar = await availabilityDb.VehicleCalendars
                .AsNoTracking()
                .Include(c => c.Entries)
                .FirstOrDefaultAsync(c => c.Id == seedVehicleId);
            recreatedCalendar.Should().NotBeNull();
            recreatedCalendar!.Entries.Should().ContainSingle(e =>
                e.BookingId == SeedBookingId && e.Type == CalendarEntryType.Booked);
        }
    }

    private sealed class MutableTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtcNow.ToUniversalTime();

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }
}
