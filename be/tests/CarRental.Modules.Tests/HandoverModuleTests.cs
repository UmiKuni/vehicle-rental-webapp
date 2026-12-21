using HandoverEntity = CarRental.Modules.Handover.Entities.Handover;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Handover.Contracts.Enums;
using CarRental.Modules.Handover.Entities;
using FluentAssertions;
using Xunit;

namespace CarRental.Modules.Tests;

public class HandoverModuleTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private static readonly Guid BookingId = Guid.NewGuid();
    private static readonly Guid VehicleId = Guid.NewGuid();
    private static readonly Guid CustomerId = Guid.NewGuid();
    private static readonly Guid OwnerId = Guid.NewGuid();

    private static HandoverContext CreateTestContext(bool isActive = true)
    {
        var ctx = new HandoverContext(BookingId, VehicleId, CustomerId, OwnerId, Now, Now.AddDays(3));
        if (!isActive)
        {
            typeof(HandoverContext).GetProperty(nameof(HandoverContext.IsActive))!
                .SetValue(ctx, false);
        }
        return ctx;
    }

    private static string MakeSha256(char fill) => new(fill, 64);

    private static string MakeBookingPhotoKey(string name) => $"handover/{BookingId:N}/{name}";

    private static void AddAllMandatoryPhotos(HandoverEntity handover)
    {
        handover.AddPhoto(PhotoCorner.FrontLeft, MakeBookingPhotoKey("fl.jpg"), MakeSha256('a'), Now);
        handover.AddPhoto(PhotoCorner.FrontRight, MakeBookingPhotoKey("fr.jpg"), MakeSha256('b'), Now);
        handover.AddPhoto(PhotoCorner.RearLeft, MakeBookingPhotoKey("rl.jpg"), MakeSha256('c'), Now);
        handover.AddPhoto(PhotoCorner.RearRight, MakeBookingPhotoKey("rr.jpg"), MakeSha256('d'), Now);
        handover.AddPhoto(PhotoCorner.Dash, MakeBookingPhotoKey("dash.jpg"), MakeSha256('e'), Now);
    }

    [Fact]
    public void Start_WithActiveContext_ShouldReturnDraftHandover()
    {
        var ctx = CreateTestContext();

        var result = HandoverEntity.Start(ctx, HandoverType.Pickup, "Paid", CustomerId, Now);

        result.IsSuccess.Should().BeTrue();
        var handover = result.Value;
        handover.Status.Should().Be(HandoverStatus.Draft);
        handover.BookingId.Should().Be(BookingId);
        handover.Type.Should().Be(HandoverType.Pickup);
        handover.Photos.Should().BeEmpty();
        handover.ConfirmedAt.Should().BeNull();
    }

    [Fact]
    public void Start_WhenContextInactive_ShouldFail()
    {
        var ctx = CreateTestContext(isActive: false);

        var result = HandoverEntity.Start(ctx, HandoverType.Pickup, "Paid", CustomerId, Now);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("handover.inactive_context");
    }

    [Fact]
    public void Start_WhenBookingStatusInvalidForType_ShouldFail()
    {
        var ctx = CreateTestContext();

        var pickupWhenInProgress = HandoverEntity.Start(ctx, HandoverType.Pickup, "InProgress", CustomerId, Now);
        pickupWhenInProgress.IsFailure.Should().BeTrue();
        pickupWhenInProgress.Error.Code.Should().Be("handover.booking_not_ready_for_pickup");

        var returnWhenPaid = HandoverEntity.Start(ctx, HandoverType.Return, "Paid", CustomerId, Now);
        returnWhenPaid.IsFailure.Should().BeTrue();
        returnWhenPaid.Error.Code.Should().Be("handover.booking_not_in_progress");
    }

    [Fact]
    public void AddPhoto_WithoutFileHash_ShouldFail()
    {
        var ctx = CreateTestContext();
        var handover = HandoverEntity.Start(ctx, HandoverType.Pickup, "Paid", CustomerId, Now).Value;

        var result = handover.AddPhoto(PhotoCorner.FrontLeft, MakeBookingPhotoKey("fl.jpg"), "", Now);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("handover.missing_hash");
    }

    [Fact]
    public void SetCondition_WithInvalidFuel_ShouldFail()
    {
        var ctx = CreateTestContext();
        var handover = HandoverEntity.Start(ctx, HandoverType.Pickup, "Paid", CustomerId, Now).Value;

        var result = handover.SetCondition(15000, 105, "Scratches on door");

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("handover.invalid_fuel");
    }

    [Fact]
    public void Confirm_WhenMissingMandatoryPhotos_ShouldFail()
    {
        var ctx = CreateTestContext();
        var handover = HandoverEntity.Start(ctx, HandoverType.Pickup, "Paid", CustomerId, Now).Value;
        handover.SetCondition(15000, 80, null);
        handover.AddPhoto(PhotoCorner.FrontLeft, MakeBookingPhotoKey("fl.jpg"), MakeSha256('a'), Now);

        var result = handover.Confirm(CustomerId, HandoverConfirmationRole.Customer, CustomerId, OwnerId, Now);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("handover.missing_mandatory_photo");
    }

    [Fact]
    public void Confirm_WhenDualSigned_ShouldTransitionToConfirmedAndBecomeImmutable()
    {
        var ctx = CreateTestContext();
        var handover = HandoverEntity.Start(ctx, HandoverType.Pickup, "Paid", CustomerId, Now).Value;
        handover.SetCondition(15000, 80, null);
        AddAllMandatoryPhotos(handover);

        handover.EnsureMutable().IsSuccess.Should().BeTrue();

        // First confirmation by customer
        var customerConfirm = handover.Confirm(CustomerId, HandoverConfirmationRole.Customer, CustomerId, OwnerId, Now);
        customerConfirm.IsSuccess.Should().BeTrue();
        handover.Status.Should().Be(HandoverStatus.Draft); // Still Draft until both confirm
        handover.ConfirmedByCustomerAt.Should().Be(Now);
        handover.ConfirmedByOwnerAt.Should().BeNull();
        handover.ConfirmedAt.Should().BeNull();

        // Attempting to tamper with condition or photos after Party 1 signed must fail
        handover.EnsureMutable().IsFailure.Should().BeTrue();
        handover.EnsureMutable().Error.Code.Should().Be("handover.immutable");
        handover.SetCondition(99_999, 10, "Tampered").Error.Code.Should().Be("handover.immutable");
        handover.AddPhoto(PhotoCorner.Dash, MakeBookingPhotoKey("dash_tampered.jpg"), MakeSha256('f'), Now).Error.Code.Should().Be("handover.immutable");

        // Second confirmation by owner
        var ownerConfirmTime = Now.AddMinutes(5);
        var ownerConfirm = handover.Confirm(OwnerId, HandoverConfirmationRole.Owner, CustomerId, OwnerId, ownerConfirmTime);
        ownerConfirm.IsSuccess.Should().BeTrue();
        handover.Status.Should().Be(HandoverStatus.Confirmed);
        handover.ConfirmedByOwnerAt.Should().Be(ownerConfirmTime);
        handover.ConfirmedAt.Should().Be(ownerConfirmTime);
        handover.EnsureMutable().IsFailure.Should().BeTrue();
        handover.EnsureMutable().Error.Code.Should().Be("handover.immutable");

        // Attempting to modify after Confirmed should fail
        var postPhoto = handover.AddPhoto(PhotoCorner.Dash, MakeBookingPhotoKey("dash2.jpg"), MakeSha256('f'), Now);
        postPhoto.IsSuccess.Should().BeFalse();
        postPhoto.Error.Code.Should().Be("handover.immutable");
        postPhoto.Error.Type.Should().Be(ErrorType.Conflict);
    }

    [Fact]
    public void Confirm_WhenNotParticipantOrRoleMismatch_ShouldFail()
    {
        var ctx = CreateTestContext();
        var handover = HandoverEntity.Start(ctx, HandoverType.Pickup, "Paid", CustomerId, Now).Value;
        handover.SetCondition(15000, 80, null);
        AddAllMandatoryPhotos(handover);

        var notParticipant = handover.Confirm(Guid.NewGuid(), HandoverConfirmationRole.Customer, CustomerId, OwnerId, Now);
        notParticipant.IsFailure.Should().BeTrue();
        notParticipant.Error.Code.Should().Be("handover.not_participant");
        notParticipant.Error.Type.Should().Be(ErrorType.Forbidden);

        var roleMismatch = handover.Confirm(CustomerId, HandoverConfirmationRole.Owner, CustomerId, OwnerId, Now);
        roleMismatch.IsFailure.Should().BeTrue();
        roleMismatch.Error.Code.Should().Be("handover.role_mismatch");
        roleMismatch.Error.Type.Should().Be(ErrorType.Forbidden);
        handover.ConfirmedByCustomerAt.Should().BeNull();
        handover.ConfirmedByOwnerAt.Should().BeNull();
    }

    [Fact]
    public void TryParseConfirmationRole_ShouldParseValidRolesAndRejectInvalid()
    {
        HandoverEntity.TryParseConfirmationRole("customer", out var c).Should().BeTrue();
        c.Should().Be(HandoverConfirmationRole.Customer);

        HandoverEntity.TryParseConfirmationRole("  Owner ", out var o).Should().BeTrue();
        o.Should().Be(HandoverConfirmationRole.Owner);

        HandoverEntity.TryParseConfirmationRole("Admin", out _).Should().BeFalse();
        HandoverEntity.TryParseConfirmationRole("0", out _).Should().BeFalse();
        HandoverEntity.TryParseConfirmationRole(" ", out _).Should().BeFalse();
        HandoverEntity.TryParseConfirmationRole(null, out _).Should().BeFalse();
    }

    [Fact]
    public void Start_WhenNotParticipant_ShouldFailWithForbidden()
    {
        var ctx = CreateTestContext();

        var result = HandoverEntity.Start(ctx, HandoverType.Pickup, "Paid", Guid.NewGuid(), Now);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("handover.not_participant");
        result.Error.Type.Should().Be(ErrorType.Forbidden);
    }

    [Fact]
    public void SetCondition_Twice_ShouldUpdateExistingConditionInPlace()
    {
        var ctx = CreateTestContext();
        var handover = HandoverEntity.Start(ctx, HandoverType.Pickup, "Paid", CustomerId, Now).Value;

        handover.SetCondition(15000, 80, "Initial").IsSuccess.Should().BeTrue();
        var originalCondition = handover.Condition;

        handover.SetCondition(15010, 75, "Updated").IsSuccess.Should().BeTrue();
        handover.Condition.Should().BeSameAs(originalCondition);
        handover.Condition!.Odometer.Should().Be(15010);
        handover.Condition.FuelLevel.Should().Be(75);
        handover.Condition.DamageNotes.Should().Be("Updated");
    }

    [Fact]
    public void Confirm_Return_WhenOdometerDecreased_ShouldFail()
    {
        var ctx = CreateTestContext();
        var handover = HandoverEntity.Start(ctx, HandoverType.Return, "InProgress", CustomerId, Now).Value;
        handover.SetCondition(14900, 80, null); // Less than pickup (15000)
        AddAllMandatoryPhotos(handover);

        var result = handover.Confirm(CustomerId, HandoverConfirmationRole.Customer, CustomerId, OwnerId, Now, pickupOdometer: 15000);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("handover.odometer_decreased");
    }

    [Fact]
    public void CalculateDrivenDistanceKm_And_OverKmFee_ShouldEnforceDomainFormulas()
    {
        var partialDayCtx = new HandoverContext(BookingId, VehicleId, CustomerId, OwnerId, Now, Now.AddHours(6));
        partialDayCtx.GetBillableDays().Should().Be(1);

        var exactTwoDayCtx = new HandoverContext(BookingId, VehicleId, CustomerId, OwnerId, Now, Now.AddDays(2));
        exactTwoDayCtx.GetBillableDays().Should().Be(2);

        var overTwoDayCtx = new HandoverContext(BookingId, VehicleId, CustomerId, OwnerId, Now, Now.AddDays(2).AddHours(1));
        overTwoDayCtx.GetBillableDays().Should().Be(3);

        var pickup = HandoverEntity.Start(exactTwoDayCtx, HandoverType.Pickup, "Paid", CustomerId, Now).Value;
        pickup.SetCondition(10_000, 100, null);
        pickup.CalculateDrivenDistanceKm(10_000).Should().BeNull();
        pickup.CalculateOverKmFee(exactTwoDayCtx, 10_000, 200, 5_000m).Should().BeNull();

        var retNoCondition = HandoverEntity.Start(exactTwoDayCtx, HandoverType.Return, "InProgress", CustomerId, Now).Value;
        retNoCondition.CalculateDrivenDistanceKm(10_000).Should().BeNull();
        retNoCondition.CalculateOverKmFee(exactTwoDayCtx, 10_000, 200, 5_000m).Should().BeNull();

        retNoCondition.SetCondition(10_550, 80, null);
        retNoCondition.CalculateDrivenDistanceKm(null).Should().BeNull();
        retNoCondition.CalculateDrivenDistanceKm(10_000).Should().Be(550);

        // 2 days * 200 km = 400 km allowed => 150 over * 5,000 = 750,000
        retNoCondition.CalculateOverKmFee(exactTwoDayCtx, 10_000, 200, 5_000m).Should().Be(750_000m);

        // Within limit => 0
        retNoCondition.SetCondition(10_300, 80, null);
        retNoCondition.CalculateOverKmFee(exactTwoDayCtx, 10_000, 200, 5_000m).Should().Be(0m);
        retNoCondition.CalculateOverKmFee(exactTwoDayCtx, null, 200, 5_000m).Should().BeNull();
    }

    [Fact]
    public void Start_Pickup_ShouldEnforceEarlyGraceWindowAndEndTimeBoundaryForAdvanceBooking()
    {
        var nextMonday = Now.AddDays(7);
        var followingMonday = nextMonday.AddDays(7);
        var weekCtx = new HandoverContext(BookingId, VehicleId, CustomerId, OwnerId, nextMonday, followingMonday);

        // Trying to pick up days before scheduled Monday start -> rejected
        var daysEarly = HandoverEntity.Start(weekCtx, HandoverType.Pickup, "Paid", CustomerId, Now);
        daysEarly.IsFailure.Should().BeTrue();
        daysEarly.Error.Code.Should().Be("handover.pickup_too_early");
        daysEarly.Error.Type.Should().Be(ErrorType.Conflict);

        // Trying to pick up 2h01m before start -> rejected
        var justBeforeGrace = HandoverEntity.Start(weekCtx, HandoverType.Pickup, "Paid", CustomerId, nextMonday.AddHours(-2).AddMinutes(-1));
        justBeforeGrace.IsFailure.Should().BeTrue();
        justBeforeGrace.Error.Code.Should().Be("handover.pickup_too_early");

        // Exactly at 2h grace boundary -> allowed
        var atGraceBoundary = HandoverEntity.Start(weekCtx, HandoverType.Pickup, "Paid", CustomerId, nextMonday.AddHours(-2));
        atGraceBoundary.IsSuccess.Should().BeTrue();

        // At or after booking EndTime -> rejected
        var afterEnd = HandoverEntity.Start(weekCtx, HandoverType.Pickup, "Paid", CustomerId, followingMonday);
        afterEnd.IsFailure.Should().BeTrue();
        afterEnd.Error.Code.Should().Be("handover.booking_window_expired");
        afterEnd.Error.Type.Should().Be(ErrorType.Conflict);
    }
}
