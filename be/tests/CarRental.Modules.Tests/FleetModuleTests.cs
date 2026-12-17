using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.Modules.Fleet.Contracts.Enums;
using CarRental.Modules.Fleet.Entities;
using FluentAssertions;
using Xunit;

namespace CarRental.Modules.Tests;

public class FleetModuleTests
{
    private static readonly GeoPoint TestLocation = new(10.7769, 106.7009);
    private const string TestAddress = "123 Nguyen Hue, Ben Nghe, District 1, Ho Chi Minh City";

    private static Vehicle CreateTestVehicle()
    {
        return Vehicle.Create(
            Guid.NewGuid(),
            "51K-999.88",
            Guid.NewGuid(),
            Guid.NewGuid(),
            TransmissionType.Auto,
            5,
            TestLocation,
            TestAddress).Value;
    }

    [Fact]
    public void Create_WithValidParameters_ShouldReturnDraftVehicle()
    {
        var vehicle = CreateTestVehicle();

        vehicle.Should().NotBeNull();
        vehicle.PlateNumber.Should().Be("51K-999.88");
        vehicle.Status.Should().Be(VehicleStatus.Draft);
        vehicle.Seats.Should().Be(5);
        vehicle.HiddenByAdmin.Should().BeFalse();
        vehicle.Images.Should().BeEmpty();
    }

    [Fact]
    public void Create_WithInvalidParameters_ShouldFail()
    {
        var emptyOwner = Vehicle.Create(Guid.Empty, "51K-12345", Guid.NewGuid(), Guid.NewGuid(), TransmissionType.Auto, 5, TestLocation, TestAddress);
        emptyOwner.IsSuccess.Should().BeFalse();
        emptyOwner.Error.Code.Should().Be("fleet.invalid_owner");

        var emptyPlate = Vehicle.Create(Guid.NewGuid(), "", Guid.NewGuid(), Guid.NewGuid(), TransmissionType.Auto, 5, TestLocation, TestAddress);
        emptyPlate.IsSuccess.Should().BeFalse();
        emptyPlate.Error.Code.Should().Be("fleet.invalid_plate");

        var zeroSeats = Vehicle.Create(Guid.NewGuid(), "51K-12345", Guid.NewGuid(), Guid.NewGuid(), TransmissionType.Auto, 0, TestLocation, TestAddress);
        zeroSeats.IsSuccess.Should().BeFalse();
        zeroSeats.Error.Code.Should().Be("fleet.invalid_seats");

        var emptyAddress = Vehicle.Create(Guid.NewGuid(), "51K-12345", Guid.NewGuid(), Guid.NewGuid(), TransmissionType.Auto, 5, TestLocation, "   ");
        emptyAddress.IsSuccess.Should().BeFalse();
        emptyAddress.Error.Code.Should().Be("fleet.invalid_address");
    }

    [Fact]
    public void UpdateDetails_WithValidData_ShouldUpdateProperties()
    {
        var vehicle = CreateTestVehicle();
        var newBrandId = Guid.NewGuid();
        var newModelId = Guid.NewGuid();
        var newLocation = new GeoPoint(10.8231, 106.6297);

        var result = vehicle.UpdateDetails(newBrandId, newModelId, TransmissionType.Manual, 7, newLocation, "Tan Binh, HCMC");

        result.IsSuccess.Should().BeTrue();
        vehicle.BrandId.Should().Be(newBrandId);
        vehicle.ModelId.Should().Be(newModelId);
        vehicle.Transmission.Should().Be(TransmissionType.Manual);
        vehicle.Seats.Should().Be(7);
        vehicle.Location.Should().Be(newLocation);
        vehicle.Address.Should().Be("Tan Binh, HCMC");
    }

    [Fact]
    public void UpdateDetails_WithInvalidSeats_ShouldFail()
    {
        var vehicle = CreateTestVehicle();

        var result = vehicle.UpdateDetails(Guid.NewGuid(), Guid.NewGuid(), TransmissionType.Auto, 0, TestLocation, "Address");

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("fleet.invalid_seats");
    }

    [Fact]
    public void AddImage_FirstImage_ShouldBePrimary()
    {
        var vehicle = CreateTestVehicle();

        var result1 = vehicle.AddImage("vehicles/img1.jpg");
        result1.IsSuccess.Should().BeTrue();
        vehicle.Images.Should().HaveCount(1);
        vehicle.Images.First().IsPrimary.Should().BeTrue();

        var result2 = vehicle.AddImage("vehicles/img2.jpg");
        result2.IsSuccess.Should().BeTrue();
        vehicle.Images.Should().HaveCount(2);
        vehicle.Images.Last().IsPrimary.Should().BeFalse();
    }

    [Fact]
    public void AddImage_WithEmptyKey_ShouldFail()
    {
        var vehicle = CreateTestVehicle();

        var result = vehicle.AddImage("   ");

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("fleet.invalid_image");
    }

    [Fact]
    public void SetPrimaryImage_ShouldDemotePreviousPrimary()
    {
        var vehicle = CreateTestVehicle();
        vehicle.AddImage("vehicles/img1.jpg");
        vehicle.AddImage("vehicles/img2.jpg");

        var secondImageId = vehicle.Images.Last().Id;
        var result = vehicle.SetPrimaryImage(secondImageId);

        result.IsSuccess.Should().BeTrue();
        vehicle.Images.First().IsPrimary.Should().BeFalse();
        vehicle.Images.Last().IsPrimary.Should().BeTrue();
    }

    [Fact]
    public void SetPrimaryImage_NonExistent_ShouldFail()
    {
        var vehicle = CreateTestVehicle();
        vehicle.AddImage("vehicles/img1.jpg");

        var result = vehicle.SetPrimaryImage(Guid.NewGuid());

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("fleet.image_not_found");
    }

    [Fact]
    public void RemoveImage_WhenPrimary_ShouldAssignNewPrimaryImage()
    {
        var vehicle = CreateTestVehicle();
        vehicle.AddImage("vehicles/img1.jpg");
        vehicle.AddImage("vehicles/img2.jpg");

        var firstImageId = vehicle.Images.First().Id;
        var result = vehicle.RemoveImage(firstImageId);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be("vehicles/img1.jpg");
        vehicle.Images.Should().HaveCount(1);
        vehicle.Images.First().IsPrimary.Should().BeTrue();
    }

    [Fact]
    public void RemoveImage_NonExistent_ShouldFail()
    {
        var vehicle = CreateTestVehicle();
        vehicle.AddImage("vehicles/img1.jpg");

        var result = vehicle.RemoveImage(Guid.NewGuid());

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("fleet.image_not_found");
    }

    [Fact]
    public void RemoveImage_SubmittedVehicle_ShouldKeepAtLeastThreePhotos()
    {
        var vehicle = CreateTestVehicle();
        vehicle.AddImage("vehicles/img1.jpg");
        vehicle.AddImage("vehicles/img2.jpg");
        vehicle.AddImage("vehicles/img3.jpg");
        vehicle.SubmitForApproval();

        var result = vehicle.RemoveImage(vehicle.Images.First().Id);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("fleet.insufficient_images");
        vehicle.Images.Should().HaveCount(3);
    }

    [Fact]
    public void SubmitForApproval_WithFewerThan3Images_ShouldFail()
    {
        var vehicle = CreateTestVehicle();
        vehicle.AddImage("vehicles/img1.jpg");
        vehicle.AddImage("vehicles/img2.jpg");

        var submitResult = vehicle.SubmitForApproval();

        submitResult.IsSuccess.Should().BeFalse();
        submitResult.Error.Code.Should().Be("fleet.insufficient_images");
    }

    [Fact]
    public void SubmitForApproval_With3Images_ShouldTransitionToPendingApproval()
    {
        var vehicle = CreateTestVehicle();
        vehicle.AddImage("vehicles/img1.jpg");
        vehicle.AddImage("vehicles/img2.jpg");
        vehicle.AddImage("vehicles/img3.jpg");

        var submitResult = vehicle.SubmitForApproval();

        submitResult.IsSuccess.Should().BeTrue();
        vehicle.Status.Should().Be(VehicleStatus.PendingApproval);
    }

    [Fact]
    public void SubmitForApproval_WhenNotDraft_ShouldFail()
    {
        var vehicle = CreateTestVehicle();
        vehicle.AddImage("vehicles/img1.jpg");
        vehicle.AddImage("vehicles/img2.jpg");
        vehicle.AddImage("vehicles/img3.jpg");
        vehicle.SubmitForApproval();

        // Trying to submit again while PendingApproval
        var reSubmitResult = vehicle.SubmitForApproval();

        reSubmitResult.IsSuccess.Should().BeFalse();
        reSubmitResult.Error.Code.Should().Be("fleet.invalid_state");
    }

    [Fact]
    public void Approve_FromPendingApproval_ShouldTransitionToPublished()
    {
        var vehicle = CreateTestVehicle();
        vehicle.AddImage("vehicles/img1.jpg");
        vehicle.AddImage("vehicles/img2.jpg");
        vehicle.AddImage("vehicles/img3.jpg");
        vehicle.SubmitForApproval();

        var adminId = Guid.NewGuid();
        var approveResult = vehicle.Approve(adminId, DateTimeOffset.UtcNow);

        approveResult.IsSuccess.Should().BeTrue();
        vehicle.Status.Should().Be(VehicleStatus.Published);
        vehicle.Approvals.Should().HaveCount(1);
        vehicle.Approvals.First().Decision.Should().Be(ApprovalDecision.Approved);
        vehicle.Approvals.First().AdminId.Should().Be(adminId);
    }

    [Fact]
    public void Approve_WhenInDraftStatus_ShouldFail()
    {
        var vehicle = CreateTestVehicle();

        var result = vehicle.Approve(Guid.NewGuid(), DateTimeOffset.UtcNow);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("fleet.invalid_state");
    }

    [Fact]
    public void Reject_FromPendingApproval_ShouldTransitionBackToDraft()
    {
        var vehicle = CreateTestVehicle();
        vehicle.AddImage("vehicles/img1.jpg");
        vehicle.AddImage("vehicles/img2.jpg");
        vehicle.AddImage("vehicles/img3.jpg");
        vehicle.SubmitForApproval();

        var adminId = Guid.NewGuid();
        var rejectResult = vehicle.Reject(adminId, "Inadequate photos of vehicle interior.", DateTimeOffset.UtcNow);

        rejectResult.IsSuccess.Should().BeTrue();
        vehicle.Status.Should().Be(VehicleStatus.Draft);
        vehicle.Approvals.Should().HaveCount(1);
        vehicle.Approvals.First().Decision.Should().Be(ApprovalDecision.Rejected);
        vehicle.Approvals.First().Reason.Should().Contain("interior");
    }

    [Fact]
    public void Reject_WhenInDraftStatus_ShouldFail()
    {
        var vehicle = CreateTestVehicle();

        var result = vehicle.Reject(Guid.NewGuid(), "Cannot reject a draft", DateTimeOffset.UtcNow);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("fleet.invalid_state");
    }

    [Fact]
    public void Unpublish_ByAdmin_ShouldHideAndRequireReapproval()
    {
        var vehicle = CreateTestVehicle();
        vehicle.AddImage("vehicles/img1.jpg");
        vehicle.AddImage("vehicles/img2.jpg");
        vehicle.AddImage("vehicles/img3.jpg");
        vehicle.SubmitForApproval();
        vehicle.Approve(Guid.NewGuid(), DateTimeOffset.UtcNow);

        var adminId = Guid.NewGuid();
        var unpublishResult = vehicle.Unpublish(adminId, "Safety violation", DateTimeOffset.UtcNow);

        unpublishResult.IsSuccess.Should().BeTrue();
        vehicle.Status.Should().Be(VehicleStatus.Hidden);
        vehicle.HiddenByAdmin.Should().BeTrue();

        // Owner trying to unhide should fail
        var showResult = vehicle.Show();
        showResult.IsSuccess.Should().BeFalse();
        showResult.Error.Code.Should().Be("fleet.hidden_by_admin");
    }

    [Fact]
    public void Unpublish_WhenNotPublished_ShouldFail()
    {
        var vehicle = CreateTestVehicle();

        var result = vehicle.Unpublish(Guid.NewGuid(), "Reason", DateTimeOffset.UtcNow);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("fleet.invalid_state");
    }

    [Fact]
    public void Hide_And_Show_ByOwner_ShouldWorkWhenNotHiddenByAdmin()
    {
        var vehicle = CreateTestVehicle();
        vehicle.AddImage("vehicles/img1.jpg");
        vehicle.AddImage("vehicles/img2.jpg");
        vehicle.AddImage("vehicles/img3.jpg");
        vehicle.SubmitForApproval();
        vehicle.Approve(Guid.NewGuid(), DateTimeOffset.UtcNow);

        var hideResult = vehicle.Hide();
        hideResult.IsSuccess.Should().BeTrue();
        vehicle.Status.Should().Be(VehicleStatus.Hidden);

        var showResult = vehicle.Show();
        showResult.IsSuccess.Should().BeTrue();
        vehicle.Status.Should().Be(VehicleStatus.Published);
    }

    [Fact]
    public void Hide_WhenNotPublished_ShouldFail()
    {
        var vehicle = CreateTestVehicle();

        var result = vehicle.Hide();

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("fleet.invalid_state");
    }

    [Fact]
    public void Show_WhenNotHidden_ShouldFail()
    {
        var vehicle = CreateTestVehicle();

        var result = vehicle.Show();

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("fleet.invalid_state");
    }

    // =========================================================================
    // VehicleBrand & VehicleModel Tests
    // =========================================================================

    [Fact]
    public void VehicleBrand_CreateAndUpdateName_ShouldTrimAndRejectEmptyNames()
    {
        var brandResult = VehicleBrand.Create(Guid.NewGuid(), "  Toyota  ");
        brandResult.IsSuccess.Should().BeTrue();
        var brand = brandResult.Value;
        brand.Name.Should().Be("Toyota");

        var updateResult = brand.UpdateName("  Honda Motors  ");
        updateResult.IsSuccess.Should().BeTrue();
        brand.Name.Should().Be("Honda Motors");

        var invalidUpdate = brand.UpdateName("   ");
        invalidUpdate.IsSuccess.Should().BeFalse();
        brand.Name.Should().Be("Honda Motors");
    }

    [Fact]
    public void VehicleModel_CreateAndUpdate_ShouldValidateAndTrimValues()
    {
        var initialBrandId = Guid.NewGuid();
        var modelResult = VehicleModel.Create(Guid.NewGuid(), initialBrandId, "Civic");
        modelResult.IsSuccess.Should().BeTrue();
        var model = modelResult.Value;

        var newBrandId = Guid.NewGuid();
        var updateResult = model.Update(newBrandId, "  Accord Sedan  ");
        updateResult.IsSuccess.Should().BeTrue();

        model.BrandId.Should().Be(newBrandId);
        model.Name.Should().Be("Accord Sedan");

        model.EnsureBelongsToBrand(Guid.NewGuid()).Error.Code
            .Should().Be("fleet.model_brand_mismatch");
        model.EnsureBelongsToBrand(newBrandId).IsSuccess.Should().BeTrue();

        var invalid = VehicleModel.Create(Guid.NewGuid(), Guid.Empty, "Model");
        invalid.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public void EnsureOwnedBy_ShouldRejectNonOwners()
    {
        var vehicle = CreateTestVehicle();

        var result = vehicle.EnsureOwnedBy(Guid.NewGuid());

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("fleet.owner_required");
        vehicle.EnsureOwnedBy(vehicle.OwnerId).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void Create_And_UpdateDetails_ShouldEnforceVehicleTypeAndSeatsBounds()
    {
        var motorbike = Vehicle.Create(
            Guid.NewGuid(),
            "59P1-123.45",
            Guid.NewGuid(),
            Guid.NewGuid(),
            TransmissionType.Auto,
            2,
            TestLocation,
            TestAddress,
            VehicleType.Motorbike);
        motorbike.IsSuccess.Should().BeTrue();
        motorbike.Value.VehicleType.Should().Be(VehicleType.Motorbike);
        motorbike.Value.Seats.Should().Be(2);

        Vehicle.Create(Guid.NewGuid(), "59P1-123.46", Guid.NewGuid(), Guid.NewGuid(), TransmissionType.Auto, 1, TestLocation, TestAddress, VehicleType.Motorbike)
            .IsSuccess.Should().BeTrue();

        var motorbikeTooManySeats = Vehicle.Create(
            Guid.NewGuid(), "59P1-123.47", Guid.NewGuid(), Guid.NewGuid(), TransmissionType.Auto, 3, TestLocation, TestAddress, VehicleType.Motorbike);
        motorbikeTooManySeats.IsFailure.Should().BeTrue();
        motorbikeTooManySeats.Error.Code.Should().Be("fleet.invalid_seats");

        var carOneSeat = Vehicle.Create(
            Guid.NewGuid(), "51A-123.48", Guid.NewGuid(), Guid.NewGuid(), TransmissionType.Auto, 1, TestLocation, TestAddress, VehicleType.Car);
        carOneSeat.IsFailure.Should().BeTrue();
        carOneSeat.Error.Code.Should().Be("fleet.invalid_seats");

        var carTooManySeats = Vehicle.Create(
            Guid.NewGuid(), "51A-123.49", Guid.NewGuid(), Guid.NewGuid(), TransmissionType.Auto, 17, TestLocation, TestAddress, VehicleType.Car);
        carTooManySeats.IsFailure.Should().BeTrue();
        carTooManySeats.Error.Code.Should().Be("fleet.invalid_seats");

        var invalidType = Vehicle.Create(
            Guid.NewGuid(), "51A-123.50", Guid.NewGuid(), Guid.NewGuid(), TransmissionType.Auto, 4, TestLocation, TestAddress, (VehicleType)99);
        invalidType.IsFailure.Should().BeTrue();
        invalidType.Error.Code.Should().Be("fleet.invalid_vehicle_type");

        var updateToInvalidSeats = motorbike.Value.UpdateDetails(
            Guid.NewGuid(), Guid.NewGuid(), TransmissionType.Manual, 4, TestLocation, TestAddress, VehicleType.Motorbike);
        updateToInvalidSeats.IsFailure.Should().BeTrue();
        updateToInvalidSeats.Error.Code.Should().Be("fleet.invalid_seats");
    }

    [Fact]
    public void VehicleModel_EnsureMatchesVehicleType_ShouldValidateTypeCompatibility()
    {
        var model = VehicleModel.Create(Guid.NewGuid(), Guid.NewGuid(), "Vision", VehicleType.Motorbike).Value;
        model.VehicleType.Should().Be(VehicleType.Motorbike);
        model.EnsureMatchesVehicleType(VehicleType.Motorbike).IsSuccess.Should().BeTrue();

        var mismatch = model.EnsureMatchesVehicleType(VehicleType.Car);
        mismatch.IsFailure.Should().BeTrue();
        mismatch.Error.Code.Should().Be("fleet.model_vehicle_type_mismatch");
    }
}
