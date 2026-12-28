using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using CarRental.Modules.Users.Contracts.Enums;
using CarRental.Modules.Users.Data;
using CarRental.Modules.Users.Entities;
using CarRental.Modules.Users.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace CarRental.Modules.Tests;

public class UsersModuleTests
{
    [Theory]
    [InlineData("AB12345")]
    [InlineData("VN-123456789012345678901234567")]
    public void IdentityDocument_ValidateNumber_InternationalPermitAcceptsFiveToThirtyLettersDigitsAndHyphens(string number)
    {
        IdentityDocument.ValidateNumber(DocumentType.GPLX, number, LicenseClass.IDP)
            .IsSuccess.Should().BeTrue();
    }

    [Theory]
    [InlineData("AB12")]
    [InlineData("VN 12345")]
    [InlineData("VN_12345")]
    [InlineData("VN-1234567890123456789012345678")]
    public void IdentityDocument_ValidateNumber_InternationalPermitRejectsInvalidNumber(string number)
    {
        IdentityDocument.ValidateNumber(DocumentType.GPLX, number, LicenseClass.IDP)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void IdentityDocument_ValidateNumber_DomesticLicenseStillRequiresTwelveDigits()
    {
        IdentityDocument.ValidateNumber(DocumentType.GPLX, "123456789012", LicenseClass.B2)
            .IsSuccess.Should().BeTrue();
        IdentityDocument.ValidateNumber(DocumentType.GPLX, "AB12345", LicenseClass.B2)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Register_ShouldInitializeWithCustomerRoleAndActiveStatus()
    {
        var result = User.Register("renter@example.com", "0901234567", "hashed_password");

        result.IsSuccess.Should().BeTrue();
        var user = result.Value;
        user.Email.Should().Be("renter@example.com");
        user.Phone.Should().Be("0901234567");
        user.Role.Should().Be(UserRole.Customer);
        user.Status.Should().Be(UserStatus.Active);
        user.IdentityDocuments.Should().BeEmpty();
    }

    [Fact]
    public void Register_ShouldTrimAndLowercaseEmail()
    {
        var result = User.Register("  Renter.ABC@EXAMPLE.COM  ", "  0901234567  ", "pwd");

        result.IsSuccess.Should().BeTrue();
        var user = result.Value;
        user.Email.Should().Be("renter.abc@example.com");
        user.Phone.Should().Be("0901234567");
    }

    [Fact]
    public void Register_WithInvalidData_ShouldFail()
    {
        var emptyEmail = User.Register("", "0901234567", "pwd");
        emptyEmail.IsSuccess.Should().BeFalse();
        emptyEmail.Error.Code.Should().Be("users.invalid_email");

        var emptyPhone = User.Register("test@test.com", "", "pwd");
        emptyPhone.IsSuccess.Should().BeFalse();
        emptyPhone.Error.Code.Should().Be("users.invalid_phone");

        var emptyPwd = User.Register("test@test.com", "0901234567", "");
        emptyPwd.IsSuccess.Should().BeFalse();
        emptyPwd.Error.Code.Should().Be("users.invalid_password");
    }

    [Fact]
    public void UpdateProfile_ShouldCreateOrUpdateCustomerProfile()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;

        var result = user.UpdateProfile("Nguyen Van A", "123 Nguyen Hue");
        result.IsSuccess.Should().BeTrue();
        user.CustomerProfile.Should().NotBeNull();
        user.CustomerProfile!.FullName.Should().Be("Nguyen Van A");
        user.CustomerProfile.Address.Should().Be("123 Nguyen Hue");

        user.UpdateProfile("Nguyen Van B", "456 Le Loi");
        user.CustomerProfile.FullName.Should().Be("Nguyen Van B");
    }

    [Fact]
    public void UpdateProfile_WhenBanned_ShouldFail()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;
        user.Ban(Guid.NewGuid(), "Policy violation");

        var result = user.UpdateProfile("Nguyen Van A", "123 Nguyen Hue");

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("users.banned");
    }

    [Fact]
    public void UpdateProfile_WithEmptyFullName_ShouldFail()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;

        var result = user.UpdateProfile("   ", "123 Nguyen Hue");

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("users.invalid_fullname");
    }

    [Fact]
    public void UpdateVerificationProfile_WithoutExistingProfile_ShouldUseDefaultNameAndProvidedAddress()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;

        var result = user.UpdateVerificationProfile(null, "123 Nguyen Hue");

        result.IsSuccess.Should().BeTrue();
        user.CustomerProfile!.FullName.Should().Be("Verified Customer");
        user.CustomerProfile.Address.Should().Be("123 Nguyen Hue");
    }

    [Fact]
    public void UpdateVerificationProfile_WithNameAndNoAddress_ShouldPreserveExistingAddress()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;
        user.UpdateProfile("Old Name", "123 Nguyen Hue");

        var result = user.UpdateVerificationProfile("New Name", null);

        result.IsSuccess.Should().BeTrue();
        user.CustomerProfile!.FullName.Should().Be("New Name");
        user.CustomerProfile.Address.Should().Be("123 Nguyen Hue");
    }

    [Fact]
    public void UpdateVerificationProfile_WithoutName_WhenProfileExists_ShouldLeaveProfileUnchanged()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;
        user.UpdateProfile("Existing Name", "123 Nguyen Hue");

        var result = user.UpdateVerificationProfile(null, "456 Le Loi");

        result.IsSuccess.Should().BeTrue();
        user.CustomerProfile!.FullName.Should().Be("Existing Name");
        user.CustomerProfile.Address.Should().Be("123 Nguyen Hue");
    }

    [Fact]
    public void UpdateVerificationProfile_WhenBanned_ShouldFail()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;
        user.Ban(Guid.NewGuid(), "Violation");

        var result = user.UpdateVerificationProfile(null, null);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("users.banned");
    }

    [Fact]
    public void AddIdentityDocument_SameType_ShouldReplacePreviousDocument()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;

        var result1 = user.AddIdentityDocument(DocumentType.CCCD, "keys/old_cccd.jpg");
        result1.IsSuccess.Should().BeTrue();
        user.IdentityDocuments.Should().HaveCount(1);
        user.IdentityDocuments.First().StorageKey.Should().Be("keys/old_cccd.jpg");

        var result2 = user.AddIdentityDocument(DocumentType.CCCD, "keys/new_cccd.jpg");
        result2.IsSuccess.Should().BeTrue();
        user.IdentityDocuments.Should().HaveCount(1);
        user.IdentityDocuments.First().StorageKey.Should().Be("keys/new_cccd.jpg");
    }

    [Fact]
    public void AddIdentityDocument_WhenBanned_ShouldFail()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;
        user.Ban(Guid.NewGuid(), "Violation");

        var result = user.AddIdentityDocument(DocumentType.CCCD, "keys/doc.jpg");

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("users.banned");
    }

    [Fact]
    public void SubmitIdentityDocument_WithoutNewStorageKey_WhenBanned_ShouldFail()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;
        user.AddIdentityDocument(DocumentType.CCCD, "keys/doc.jpg");
        user.Ban(Guid.NewGuid(), "Violation");

        var result = user.SubmitIdentityDocument(DocumentType.CCCD, null);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("users.banned");
    }

    [Fact]
    public void SubmitIdentityDocument_WithoutStorageKey_WhenDocumentExists_ShouldSucceed()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;
        user.AddIdentityDocument(DocumentType.CCCD, "keys/doc.jpg");

        var result = user.SubmitIdentityDocument(DocumentType.CCCD, null);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void AddIdentityDocument_WithEmptyKey_ShouldFail()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;

        var result = user.AddIdentityDocument(DocumentType.CCCD, "   ");

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("users.invalid_document");
    }

    [Fact]
    public void VerifyDocument_WhenNotFound_ShouldFail()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;

        var result = user.VerifyDocument(Guid.NewGuid(), Guid.NewGuid(), true);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("users.document_not_found");
    }

    [Fact]
    public void VerifyDocument_WhenRejected_ShouldSetStatusAndReason()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;
        user.AddIdentityDocument(DocumentType.CCCD, "keys/blurry.jpg");
        var docId = user.IdentityDocuments.First().Id;

        var result = user.VerifyDocument(docId, Guid.NewGuid(), false, "Image is blurry");

        result.IsSuccess.Should().BeTrue();
        var doc = user.IdentityDocuments.First();
        doc.VerificationStatus.Should().Be(DocumentVerificationStatus.Rejected);
        doc.RejectReason.Should().Be("Image is blurry");
    }

    [Fact]
    public void VerifyDocument_WhenRejectedWithoutReason_ShouldFail()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;
        user.AddIdentityDocument(DocumentType.CCCD, "keys/doc.jpg");
        var document = user.IdentityDocuments.Single();

        var result = user.VerifyDocument(document.Id, Guid.NewGuid(), false);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("users.reject_reason_required");
        document.VerificationStatus.Should().Be(DocumentVerificationStatus.Pending);
    }

    [Theory]
    [InlineData(DocumentType.CCCD, "123456789", true)]
    [InlineData(DocumentType.CCCD, "12345678", false)]
    [InlineData(DocumentType.GPLX, "123456789012", true)]
    [InlineData(DocumentType.GPLX, "12345678901", false)]
    public void IdentityDocument_ValidateNumber_ShouldApplyDocumentSpecificRules(
        DocumentType type,
        string number,
        bool expectedSuccess)
    {
        var result = IdentityDocument.ValidateNumber(type, number);

        result.IsSuccess.Should().Be(expectedSuccess);
    }

    [Fact]
    public void SubmitOwnerOnboarding_And_Approve_ShouldUpgradeRoleToOwner()
    {
        var user = User.Register("owner@test.com", "0901234567", "pwd").Value;

        var submitResult = user.SubmitOwnerOnboarding("0102030405");
        submitResult.IsSuccess.Should().BeTrue();
        user.OwnerProfile.Should().NotBeNull();
        user.OwnerProfile!.TaxCode.Should().Be("0102030405");
        user.OwnerProfile.ApprovalStatus.Should().Be(OwnerApprovalStatus.Pending);

        var adminId = Guid.NewGuid();
        var approveResult = user.ApproveOwner(adminId);
        approveResult.IsSuccess.Should().BeTrue();
        user.Role.Should().Be(UserRole.Owner);
        user.OwnerProfile.ApprovalStatus.Should().Be(OwnerApprovalStatus.Approved);
    }

    [Fact]
    public void SubmitOwnerOnboarding_Resubmit_ShouldUpdateTaxCodeAndResetPending()
    {
        var user = User.Register("owner@test.com", "0901234567", "pwd").Value;
        user.SubmitOwnerOnboarding("0102030405", ["owner-docs/old.pdf"]);
        user.RejectOwner(Guid.NewGuid(), "Invalid tax code");

        var resubmitResult = user.SubmitOwnerOnboarding("0999999999", [" owner-docs/new.pdf "]);

        resubmitResult.IsSuccess.Should().BeTrue();
        user.OwnerProfile!.TaxCode.Should().Be("0999999999");
        user.OwnerProfile.BusinessDocKeys.Should().ContainSingle().Which.Should().Be("owner-docs/new.pdf");
        user.OwnerProfile.ApprovalStatus.Should().Be(OwnerApprovalStatus.Pending);
        user.OwnerProfile.RejectReason.Should().BeNull();
    }

    [Fact]
    public void OwnerProfile_BusinessDocumentKeys_UsesStringJsonbConverter()
    {
        var options = new DbContextOptionsBuilder<UsersDbContext>()
            .UseNpgsql("Host=localhost;Database=unused;Username=unused;Password=unused")
            .Options;
        using var dbContext = new UsersDbContext(options);
        var property = dbContext.Model.FindEntityType(typeof(OwnerProfile))!
            .FindProperty("_businessDocKeys")!;

        property.ClrType.Should().Be(typeof(List<string>));
        var converter = property.GetValueConverter()!;
        converter.ProviderClrType.Should().Be(typeof(string));

        var keys = new List<string> { "owner-docs/one.pdf", "owner-docs/two.png" };
        var json = converter.ConvertToProvider(keys);
        var roundTrip = converter.ConvertFromProvider(json);

        roundTrip.Should().BeEquivalentTo(keys);
    }

    [Fact]
    public void SubmitOwnerOnboarding_WhenPending_ShouldRejectDuplicateSubmission()
    {
        var user = User.Register("owner@test.com", "0901234567", "pwd").Value;
        user.SubmitOwnerOnboarding("0102030405");

        var result = user.SubmitOwnerOnboarding("0999999999");

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("users.owner_onboarding_pending");
    }

    [Fact]
    public void SubmitOwnerOnboarding_WhenAdmin_ShouldRejectSubmission()
    {
        var user = User.RegisterAdmin("admin@test.com", "0901234567", "pwd").Value;

        var result = user.SubmitOwnerOnboarding("0102030405");

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("users.invalid_role_for_owner_onboarding");
    }

    [Fact]
    public void SubmitOwnerOnboarding_WhenBanned_ShouldFail()
    {
        var user = User.Register("owner@test.com", "0901234567", "pwd").Value;
        user.Ban(Guid.NewGuid(), "Banned");

        var result = user.SubmitOwnerOnboarding("0102030405");

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("users.banned");
    }

    [Fact]
    public void SubmitOwnerOnboarding_WithEmptyTaxCode_ShouldFail()
    {
        var user = User.Register("owner@test.com", "0901234567", "pwd").Value;

        var result = user.SubmitOwnerOnboarding("   ");

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("users.invalid_tax_code");
    }

    [Fact]
    public void SubmitOwnerOnboarding_WithTaxCodeLongerThan64Characters_ShouldFail()
    {
        var user = User.Register("owner@test.com", "0901234567", "pwd").Value;

        var result = user.SubmitOwnerOnboarding(new string('1', 65));

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("users.invalid_tax_code");
    }

    [Fact]
    public void SubmitOwnerOnboarding_WithMoreThanFiveDocuments_ShouldFail()
    {
        var user = User.Register("owner@test.com", "0901234567", "pwd").Value;

        var result = user.SubmitOwnerOnboarding(
            "0102030405",
            Enumerable.Range(1, 6).Select(index => $"owner-docs/{index}.pdf"));

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("users.owner_documents_limit_exceeded");
    }

    [Fact]
    public void ApproveOwner_WithoutPendingRequest_ShouldFail()
    {
        var user = User.Register("customer@test.com", "0901234567", "pwd").Value;

        var result = user.ApproveOwner(Guid.NewGuid());

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("users.no_pending_owner_request");
    }

    [Fact]
    public void RejectOwner_ShouldSetApprovalStatusToRejected()
    {
        var user = User.Register("owner@test.com", "0901234567", "pwd").Value;
        user.SubmitOwnerOnboarding("0102030405");

        var adminId = Guid.NewGuid();
        var rejectResult = user.RejectOwner(adminId, "Invalid tax code");
        rejectResult.IsSuccess.Should().BeTrue();
        user.Role.Should().Be(UserRole.Customer);
        user.OwnerProfile!.ApprovalStatus.Should().Be(OwnerApprovalStatus.Rejected);
        user.OwnerProfile.RejectReason.Should().Be("Invalid tax code");
    }

    [Fact]
    public void RejectOwner_WithoutPendingRequest_ShouldFail()
    {
        var user = User.Register("customer@test.com", "0901234567", "pwd").Value;

        var result = user.RejectOwner(Guid.NewGuid(), "Reason");

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("users.no_pending_owner_request");
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void RejectOwner_WithoutReason_ShouldFail(string reason)
    {
        var user = User.Register("customer@test.com", "0901234567", "pwd").Value;
        user.SubmitOwnerOnboarding("0102030405");

        var result = user.RejectOwner(Guid.NewGuid(), reason);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("users.owner_reject_reason_required");
    }

    [Fact]
    public void RejectOwner_WithReasonLongerThan500Characters_ShouldFail()
    {
        var user = User.Register("customer@test.com", "0901234567", "pwd").Value;
        user.SubmitOwnerOnboarding("0102030405");

        var result = user.RejectOwner(Guid.NewGuid(), new string('x', 501));

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("users.invalid_owner_reject_reason");
    }

    [Fact]
    public void GetBookingEligibility_WithoutProfileAndDocs_ShouldBeIneligible()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;

        var eligibility = user.GetBookingEligibility();
        eligibility.IsEligible.Should().BeFalse();
        eligibility.IneligibilityReason.Should().Contain("Customer profile");
    }

    [Fact]
    public void GetBookingEligibility_MissingCccd_ShouldBeIneligible()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;
        user.UpdateProfile("Nguyen Van A", "123 Nguyen Hue");
        user.AddIdentityDocument(DocumentType.GPLX, "keys/gplx.jpg");
        user.VerifyDocument(user.IdentityDocuments.First().Id, Guid.NewGuid(), true);

        var eligibility = user.GetBookingEligibility();

        eligibility.IsEligible.Should().BeFalse();
        eligibility.IneligibilityReason.Should().Contain("CCCD");
    }

    [Fact]
    public void GetBookingEligibility_MissingGplx_ShouldBeIneligible()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;
        user.UpdateProfile("Nguyen Van A", "123 Nguyen Hue");
        user.AddIdentityDocument(DocumentType.CCCD, "keys/cccd.jpg");
        user.VerifyDocument(user.IdentityDocuments.First().Id, Guid.NewGuid(), true);

        var eligibility = user.GetBookingEligibility();

        eligibility.IsEligible.Should().BeFalse();
        eligibility.IneligibilityReason.Should().Contain("GPLX");
    }

    [Fact]
    public void GetBookingEligibility_WithFullProfileAndVerifiedDocs_ShouldBeEligible()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;
        user.UpdateProfile("Nguyen Van A", "123 Nguyen Hue");

        user.AddIdentityDocument(DocumentType.CCCD, "keys/cccd.jpg");
        user.AddIdentityDocument(DocumentType.GPLX, "keys/gplx.jpg");

        var adminId = Guid.NewGuid();
        var cccdDoc = user.IdentityDocuments.First(d => d.Type == DocumentType.CCCD);
        var gplxDoc = user.IdentityDocuments.First(d => d.Type == DocumentType.GPLX);

        user.VerifyDocument(cccdDoc.Id, adminId, true);
        user.VerifyDocument(gplxDoc.Id, adminId, true);

        var eligibility = user.GetBookingEligibility();
        eligibility.IsEligible.Should().BeTrue();
        eligibility.IneligibilityReason.Should().BeNull();
    }

    [Fact]
    public void Ban_And_Unban_ShouldTransitionStatus()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;
        var adminId = Guid.NewGuid();

        user.Ban(adminId, "Fraud");
        user.Status.Should().Be(UserStatus.Banned);

        var eligibility = user.GetBookingEligibility();
        eligibility.IsEligible.Should().BeFalse();
        eligibility.IneligibilityReason.Should().Contain("banned");

        user.Unban(adminId);
        user.Status.Should().Be(UserStatus.Active);
    }

    [Fact]
    public void VerifyDocumentByTypeMock_ShouldRequireBothIdAndDriverLicenseForIsVerified()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;
        user.IsIdVerified.Should().BeFalse();
        user.IsDriverLicenseVerified.Should().BeFalse();
        user.IsVerified.Should().BeFalse();

        var verifyIdResult = user.VerifyDocumentByTypeMock(DocumentType.CCCD, "mock/cccd.jpg");
        verifyIdResult.IsSuccess.Should().BeTrue();
        user.IsIdVerified.Should().BeTrue();
        user.IsDriverLicenseVerified.Should().BeFalse();
        user.IsVerified.Should().BeFalse();

        var verifyLicenseResult = user.VerifyDocumentByTypeMock(DocumentType.GPLX, "mock/gplx.jpg");
        verifyLicenseResult.IsSuccess.Should().BeTrue();
        user.IsIdVerified.Should().BeTrue();
        user.IsDriverLicenseVerified.Should().BeTrue();
        user.IsVerified.Should().BeTrue();
        user.IdentityDocuments.Should().HaveCount(2);
    }

    [Fact]
    public void VerifyDocumentByTypeMock_WhenBanned_ShouldFail()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;
        user.Ban(Guid.NewGuid(), "Violation");

        var result = user.VerifyDocumentByTypeMock(DocumentType.CCCD);
        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("users.banned");
    }

    [Fact]
    public void RegisterAdmin_ShouldInitializeWithAdminRoleAndVerifiedStatus()
    {
        var result = User.RegisterAdmin("admin@example.com", "0900000100", "hashed_password");

        result.IsSuccess.Should().BeTrue();
        result.Value.Role.Should().Be(UserRole.Admin);
        result.Value.Status.Should().Be(UserStatus.Active);
        result.Value.IsVerified.Should().BeTrue();
    // =========================================================================
    // RefreshToken Tests
    // =========================================================================
    }
    
    [Fact]
    public void RefreshToken_WhenNotRevokedAndNotExpired_ShouldBeActive()
    {
        var now = DateTimeOffset.UtcNow;
        var token = new RefreshToken(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "hashed_token_value",
            now.AddDays(7),
            "Firefox / macOS",
            now);

        token.IsActiveAt(now).Should().BeTrue();
        token.RevokedAt.Should().BeNull();
        token.ReplacedByTokenId.Should().BeNull();
        token.DeviceInfo.Should().Be("Firefox / macOS");
    }

    [Fact]
    public void RefreshToken_WhenExpired_ShouldNotBeActive()
    {
        var now = DateTimeOffset.UtcNow;
        var token = new RefreshToken(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "hashed_token_value",
            now.AddMinutes(-5),
            "Chrome / Windows",
            now.AddDays(-7));

        token.IsActiveAt(now).Should().BeFalse();
    }

    [Fact]
    public void RefreshToken_Revoke_ShouldSetRevokedAtAndReplacedByTokenId_AndBecomeInactive()
    {
        var now = DateTimeOffset.UtcNow;
        var token = new RefreshToken(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "hashed_token_value",
            now.AddDays(7),
            "Mobile App",
            now);

        var replacedById = Guid.NewGuid();
        var revokeTime = now.AddHours(2);
        var result = token.Revoke(replacedById, revokeTime);

        result.IsSuccess.Should().BeTrue();
        token.IsActiveAt(revokeTime).Should().BeFalse();
        token.RevokedAt.Should().Be(revokeTime);
        token.ReplacedByTokenId.Should().Be(replacedById);

        var duplicateRevoke = token.Revoke(Guid.NewGuid(), revokeTime.AddMinutes(1));
        duplicateRevoke.IsSuccess.Should().BeFalse();
        token.RevokedAt.Should().Be(revokeTime);
        token.ReplacedByTokenId.Should().Be(replacedById);
    }

    [Fact]
    public void User_IsVerified_AdminDoesNotRequireIdentityDocuments()
    {
        User.IsVerifiedFor(UserRole.Admin, false, false).Should().BeTrue();
    }

    [Fact]
    public void User_IsVerified_NonAdminRequiresBothIdentityDocuments()
    {
        User.IsVerifiedFor(UserRole.Customer, true, false).Should().BeFalse();
    }

    // =========================================================================
    // TokenService Tests
    // =========================================================================

    [Fact]
    public void TokenService_CreateAccessToken_ShouldIncludeExpectedClaims()
    {
        var options = Options.Create(new JwtOptions
        {
            Issuer = "CarRental.TestIssuer",
            Audience = "CarRental.TestAudience",
            SigningKey = "test-secret-key-that-is-at-least-32-bytes-long!",
            AccessTokenMinutes = 15,
            RefreshTokenDays = 7
        });

        var tokenService = new TokenService(options, TimeProvider.System);
        var user = User.Register("testjwt@example.com", "0901112222", "pwd").Value;

        var (tokenString, expiresAt) = tokenService.CreateAccessToken(user);

        tokenString.Should().NotBeNullOrWhiteSpace();
        expiresAt.Should().BeAfter(DateTimeOffset.UtcNow);

        var handler = new JwtSecurityTokenHandler();
        var parsed = handler.ReadJwtToken(tokenString);

        parsed.Issuer.Should().Be("CarRental.TestIssuer");
        parsed.Audiences.Should().Contain("CarRental.TestAudience");
        parsed.Claims.Should().Contain(c => c.Type == JwtRegisteredClaimNames.Sub && c.Value == user.Id.Value.ToString());
        parsed.Claims.Should().Contain(c => c.Type == ClaimTypes.Role && c.Value == UserRole.Customer.ToString());
        parsed.Claims.Should().Contain(c => c.Type == ClaimTypes.Email && c.Value == "testjwt@example.com");
    }

    [Fact]
    public void TokenService_CreateRefreshToken_ShouldGenerateTokenAndMatchingHash()
    {
        var options = Options.Create(new JwtOptions
        {
            Issuer = "CarRental.TestIssuer",
            Audience = "CarRental.TestAudience",
            SigningKey = "test-secret-key-that-is-at-least-32-bytes-long!",
            AccessTokenMinutes = 15,
            RefreshTokenDays = 14
        });

        var tokenService = new TokenService(options, TimeProvider.System);

        var (rawToken, hash, expiresAt) = tokenService.CreateRefreshToken();

        rawToken.Should().NotBeNullOrWhiteSpace();
        hash.Should().NotBeNullOrWhiteSpace();
        expiresAt.Should().BeAfter(DateTimeOffset.UtcNow.AddDays(13));

        // Verifying hash matches the raw token
        var computedHash = tokenService.HashRefreshToken(rawToken);
        computedHash.Should().Be(hash);
    }

    [Fact]
    public void TokenService_HashRefreshToken_ShouldBeDeterministic()
    {
        var options = Options.Create(new JwtOptions
        {
            Issuer = "CarRental.TestIssuer",
            Audience = "CarRental.TestAudience",
            SigningKey = "test-secret-key-that-is-at-least-32-bytes-long!",
            AccessTokenMinutes = 15,
            RefreshTokenDays = 7
        });

        var tokenService = new TokenService(options, TimeProvider.System);

        var hash1 = tokenService.HashRefreshToken("sample-refresh-token");
        var hash2 = tokenService.HashRefreshToken("sample-refresh-token");

        hash1.Should().Be(hash2);
        hash1.Should().MatchRegex("^[A-F0-9]{64}$"); // SHA256 hex uppercase string
    }

    [Fact]
    public void AddIdentityDocument_ShouldSetPendingStatus()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;
        var result = user.AddIdentityDocument(DocumentType.CCCD, "identity/user1/cccd.jpg");

        result.IsSuccess.Should().BeTrue();
        user.IdentityDocuments.Should().HaveCount(1);
        var doc = user.IdentityDocuments.First();
        doc.VerificationStatus.Should().Be(DocumentVerificationStatus.Pending);
        user.IsIdVerified.Should().BeFalse();
        user.IsVerified.Should().BeFalse();
    }

    [Fact]
    public void AdminApproval_BothCccdAndGplx_ShouldVerifyUser()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;
        user.AddIdentityDocument(DocumentType.CCCD, "identity/user1/cccd.jpg");
        user.AddIdentityDocument(DocumentType.GPLX, "identity/user1/gplx.jpg");

        var cccdDoc = user.IdentityDocuments.First(d => d.Type == DocumentType.CCCD);
        var gplxDoc = user.IdentityDocuments.First(d => d.Type == DocumentType.GPLX);

        var adminId = Guid.NewGuid();

        user.VerifyDocument(cccdDoc.Id, adminId, true).IsSuccess.Should().BeTrue();
        user.IsIdVerified.Should().BeTrue();
        user.IsDriverLicenseVerified.Should().BeFalse();
        user.IsVerified.Should().BeFalse();

        user.VerifyDocument(gplxDoc.Id, adminId, true).IsSuccess.Should().BeTrue();
        user.IsIdVerified.Should().BeTrue();
        user.IsDriverLicenseVerified.Should().BeTrue();
        user.IsVerified.Should().BeTrue();
    }

    [Fact]
    public void AdminReject_ShouldSetRejectedStatusAndReason()
    {
        var user = User.Register("user@test.com", "0901234567", "pwd").Value;
        user.AddIdentityDocument(DocumentType.CCCD, "identity/user1/cccd.jpg");
        var cccdDoc = user.IdentityDocuments.First();
        var adminId = Guid.NewGuid();

        var result = user.VerifyDocument(cccdDoc.Id, adminId, false, "Image not clear");

        result.IsSuccess.Should().BeTrue();
        cccdDoc.VerificationStatus.Should().Be(DocumentVerificationStatus.Rejected);
        cccdDoc.RejectReason.Should().Be("Image not clear");
        user.IsIdVerified.Should().BeFalse();
    }

    // =========================================================================
    // Email Verification, Password Reset, and OAuth Domain Tests
    // =========================================================================

    [Fact]
    public void MarkEmailVerified_ShouldSetEmailVerifiedAndTimestamp()
    {
        var user = User.Register("verify@test.com", "0901234567", "pwd").Value;
        var verifiedAt = DateTimeOffset.UtcNow;

        user.EmailVerified.Should().BeFalse();
        user.EmailVerifiedAt.Should().BeNull();

        var result = user.MarkEmailVerified(verifiedAt);

        result.IsSuccess.Should().BeTrue();
        user.EmailVerified.Should().BeTrue();
        user.EmailVerifiedAt.Should().Be(verifiedAt);
    }

    [Fact]
    public void SetPassword_ShouldUpdatePasswordHash_AndRejectEmpty()
    {
        var now = DateTimeOffset.UtcNow;
        var user = User.RegisterExternal("oauth@test.com", "OAuth User", true, now).Value;

        user.HasPassword.Should().BeFalse();

        user.SetPassword("").IsFailure.Should().BeTrue();
        user.SetPassword("new_hashed_pwd").IsSuccess.Should().BeTrue();
        user.HasPassword.Should().BeTrue();
        user.PasswordHash.Should().Be("new_hashed_pwd");
    }

    [Fact]
    public void RegisterExternal_ShouldCreateUserWithoutPasswordOrPhone()
    {
        var now = DateTimeOffset.UtcNow;
        var result = User.RegisterExternal("  Google.User@Example.COM ", "Google User", true, now);

        result.IsSuccess.Should().BeTrue();
        var user = result.Value;
        user.Email.Should().Be("google.user@example.com");
        user.Phone.Should().BeNull();
        user.PasswordHash.Should().BeNull();
        user.HasPassword.Should().BeFalse();
        user.EmailVerified.Should().BeTrue();
        user.EmailVerifiedAt.Should().Be(now);
        user.CustomerProfile.Should().NotBeNull();
        user.CustomerProfile!.FullName.Should().Be("Google User");
    }

    [Fact]
    public void ExternalLogin_LinkAndUnlink_ShouldEnforceLastLoginMethodGuard()
    {
        var now = DateTimeOffset.UtcNow;
        var user = User.RegisterExternal("oauth@test.com", "OAuth User", true, now).Value;

        var linkResult = user.LinkExternalLogin("Google", "sub-123", "oauth@test.com", now);
        linkResult.IsSuccess.Should().BeTrue();
        user.ExternalLogins.Should().HaveCount(1);

        // Duplicate provider rejected
        user.LinkExternalLogin("google", "sub-456", "oauth@test.com", now).IsFailure.Should().BeTrue();

        // Cannot unlink only login method without password
        user.UnlinkExternalLogin("google").IsFailure.Should().BeTrue();

        // Once password is set, unlinking succeeds
        user.SetPassword("hashed_pwd").IsSuccess.Should().BeTrue();
        user.UnlinkExternalLogin("google").IsSuccess.Should().BeTrue();
        user.ExternalLogins.Should().BeEmpty();
    }

    [Fact]
    public void UserActionToken_ShouldTrackActiveExpiredAndUsedStates()
    {
        var now = DateTimeOffset.UtcNow;
        var token = new UserActionToken(
            Guid.NewGuid(),
            UserId.New(),
            UserActionTokenType.PasswordReset,
            "HASH123",
            now.AddMinutes(30),
            now);

        token.IsActiveAt(now).Should().BeTrue();
        token.IsActiveAt(now.AddMinutes(31)).Should().BeFalse();

        token.MarkUsed(now.AddMinutes(5));
        token.IsActiveAt(now.AddMinutes(6)).Should().BeFalse();
    }

    [Fact]
    public void TokenService_CreateActionToken_AndAccessTokenEmailVerifiedClaim()
    {
        var options = Options.Create(new JwtOptions
        {
            Issuer = "CarRental.TestIssuer",
            Audience = "CarRental.TestAudience",
            SigningKey = "test-secret-key-that-is-at-least-32-bytes-long!",
            AccessTokenMinutes = 15,
            RefreshTokenDays = 7
        });

        var tokenService = new TokenService(options, TimeProvider.System);
        var (raw, hash, expiresAt) = tokenService.CreateActionToken(TimeSpan.FromMinutes(30));

        raw.Should().NotBeNullOrWhiteSpace();
        raw.Should().NotContain("+").And.NotContain("/").And.NotContain("=");
        tokenService.HashActionToken(raw).Should().Be(hash);
        expiresAt.Should().BeAfter(DateTimeOffset.UtcNow.AddMinutes(29));

        var user = User.Register("verified@test.com", "0901234567", "pwd").Value;
        user.MarkEmailVerified(DateTimeOffset.UtcNow);
        var (jwt, _) = tokenService.CreateAccessToken(user);
        var parsed = new JwtSecurityTokenHandler().ReadJwtToken(jwt);
        parsed.Claims.Should().Contain(c => c.Type == "email_verified" && c.Value == "true");
    }

    [Fact]
    public async Task TransactionalEmailConsumers_ShouldSendExpectedVerificationAndResetLinks()
    {
        var sender = new Mock<CarRental.Modules.Notifications.Services.ITransactionalEmailSender>();
        var options = Options.Create(new CarRental.Modules.Notifications.Services.NotificationDeliveryOptions
        {
            FrontendBaseUrl = "https://app.carrental.test/"
        });

        var verifyConsumer = new CarRental.Modules.Notifications.EventHandlers.EmailVerificationRequestedConsumer(sender.Object, options);
        await verifyConsumer.Consume(new CarRental.Modules.Users.Contracts.Events.EmailVerificationRequestedIntegrationEvent(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            Guid.NewGuid(),
            "alice@test.com",
            "Alice",
            "tok_verify+1",
            DateTimeOffset.UtcNow.AddHours(24)));

        sender.Verify(s => s.SendAsync(
            "alice@test.com",
            "Verify your CarRental email address",
            It.Is<string>(b => b.Contains("https://app.carrental.test/verify-email?token=tok_verify%2B1")),
            It.IsAny<CancellationToken>()), Times.Once);

        var resetConsumer = new CarRental.Modules.Notifications.EventHandlers.PasswordResetRequestedConsumer(sender.Object, options);
        await resetConsumer.Consume(new CarRental.Modules.Users.Contracts.Events.PasswordResetRequestedIntegrationEvent(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            Guid.NewGuid(),
            "alice@test.com",
            "Alice",
            "tok_reset/2",
            DateTimeOffset.UtcNow.AddMinutes(30)));

        sender.Verify(s => s.SendAsync(
            "alice@test.com",
            "Reset your CarRental password",
            It.Is<string>(b => b.Contains("https://app.carrental.test/reset-password?token=tok_reset%2F2")),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void User_MultipleGplxLicenseClasses_ShouldPersistSeparatelyAndReportInEligibility()
    {
        var user = User.Register("multi_gplx@test.com", "0901234599", "pwd").Value;
        user.UpdateProfile("Multi License Driver", "HCMC");
        user.VerifyDocumentByTypeMock(DocumentType.CCCD, "mock/cccd.jpg");

        user.VerifyDocumentByTypeMock(DocumentType.GPLX, "mock/gplx-a1.jpg", LicenseClass.A1).IsSuccess.Should().BeTrue();
        user.VerifyDocumentByTypeMock(DocumentType.GPLX, "mock/gplx-b2.jpg", LicenseClass.B2).IsSuccess.Should().BeTrue();

        user.IdentityDocuments.Should().HaveCount(3);
        user.IdentityDocuments.Where(d => d.Type == DocumentType.GPLX).Select(d => d.LicenseClass)
            .Should().BeEquivalentTo(new LicenseClass?[] { LicenseClass.A1, LicenseClass.B2 });

        var eligibility = user.GetBookingEligibility();
        eligibility.IsEligible.Should().BeTrue();
        eligibility.VerifiedLicenseClasses.Should().BeEquivalentTo(new[] { LicenseClass.A1, LicenseClass.B2 });
    }

    [Fact]
    public void SubmitIdentityDocument_UploadThenSubmitWithLicenseClass_ShouldAttachClassToUnclassifiedGplx()
    {
        var user = User.Register("twostep_gplx@test.com", "0901234588", "pwd").Value;
        user.UpdateProfile("Two Step Driver", "HCMC");
        user.VerifyDocumentByTypeMock(DocumentType.CCCD, "mock/cccd.jpg");

        user.AddIdentityDocument(DocumentType.GPLX, "identity/user/gplx.jpg").IsSuccess.Should().BeTrue();
        user.IdentityDocuments.Single(d => d.Type == DocumentType.GPLX).LicenseClass.Should().BeNull();

        user.SubmitIdentityDocument(DocumentType.GPLX, null, LicenseClass.A1).IsSuccess.Should().BeTrue();
        var gplx = user.IdentityDocuments.Single(d => d.Type == DocumentType.GPLX);
        gplx.LicenseClass.Should().Be(LicenseClass.A1);

        user.VerifyDocument(gplx.Id, Guid.NewGuid(), true).IsSuccess.Should().BeTrue();
        user.GetBookingEligibility().VerifiedLicenseClasses.Should().BeEquivalentTo(new[] { LicenseClass.A1 });
    }

    [Fact]
    public void GetBookingEligibility_WithLegacyUnclassifiedGplx_ShouldReturnNullVerifiedClasses()
    {
        var user = User.Register("legacy_gplx@test.com", "0901234577", "pwd").Value;
        user.UpdateProfile("Legacy Driver", "HCMC");
        user.VerifyDocumentByTypeMock(DocumentType.CCCD, "mock/cccd.jpg");
        user.VerifyDocumentByTypeMock(DocumentType.GPLX, "mock/gplx.jpg");

        var eligibility = user.GetBookingEligibility();
        eligibility.IsEligible.Should().BeTrue();
        eligibility.VerifiedLicenseClasses.Should().BeNull();
    }
}
