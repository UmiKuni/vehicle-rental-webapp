using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CarRental.BuildingBlocks.Results;
using CarRental.BuildingBlocks.Storage;
using CarRental.IntegrationTests.Fixtures;
using CarRental.Modules.Users.Contracts.Dtos;
using CarRental.Modules.Users.Contracts.Enums;
using CarRental.Modules.Users.Data;
using CarRental.Modules.Users.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CarRental.IntegrationTests.Users;

public class UsersIntegrationTests : IntegrationTestBase
{
    public UsersIntegrationTests(CarRentalApiFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task Register_ValidRequest_ShouldCreateUserInDatabaseAndReturn201()
    {
        var request = new RegisterUserDto(
            "renter1@example.com",
            "0901234567",
            "SecurePassword123!",
            "Renter One");

        var response = await Client.PostAsJsonAsync("/api/users/register", request);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var authResult = await response.Content.ReadFromJsonAsync<AuthResultDto>();
        authResult.Should().NotBeNull();
        response.Headers.Location!.ToString().Should().Be($"/api/users/{authResult!.UserId}/profile");
        authResult.AccessToken.Should().NotBeNullOrWhiteSpace();
        authResult.RefreshToken.Should().NotBeNullOrWhiteSpace();

        // Verify persisted in PostgreSQL
        using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UsersDbContext>();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == "renter1@example.com");
        user.Should().NotBeNull();
        user!.Phone.Should().Be("+84901234567");
        user.Status.Should().Be(UserStatus.Active);
    }

    [Fact]
    public async Task Register_DuplicateEmail_ShouldReturn409Conflict()
    {
        var request = new RegisterUserDto(
            "duplicate@example.com",
            "0901111222",
            "Password123!",
            "Duplicate User");

        var firstResponse = await Client.PostAsJsonAsync("/api/users/register", request);
        firstResponse.StatusCode.Should().Be(HttpStatusCode.Created);

        var duplicateResponse = await Client.PostAsJsonAsync("/api/users/register", request);
        duplicateResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Login_ValidCredentials_ShouldReturnTokens()
    {
        var email = "login_test@example.com";
        var password = "ValidPassword123!";
        await Client.PostAsJsonAsync("/api/users/register", new RegisterUserDto(email, "0902223344", password, "Login Test"));

        var response = await Client.PostAsJsonAsync("/api/users/login", new LoginUserDto(email, password));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var authResult = await response.Content.ReadFromJsonAsync<AuthResultDto>();
        authResult.Should().NotBeNull();
        authResult!.AccessToken.Should().NotBeNullOrWhiteSpace();
        authResult.RefreshToken.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Login_InvalidPassword_ShouldReturn401Unauthorized()
    {
        var email = "wrong_pwd@example.com";
        await Client.PostAsJsonAsync("/api/users/register", new RegisterUserDto(email, "0903334455", "CorrectPassword123!", "Wrong Pwd User"));

        var response = await Client.PostAsJsonAsync("/api/users/login", new LoginUserDto(email, "WrongPassword!"));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task RefreshToken_ValidToken_ShouldRotateRefreshToken()
    {
        var email = "refresh_test@example.com";
        var password = "Password123!";
        var regResponse = await Client.PostAsJsonAsync("/api/users/register", new RegisterUserDto(email, "0904445566", password, "Refresh Test"));
        var initialAuth = await regResponse.Content.ReadFromJsonAsync<AuthResultDto>();

        var response = await Client.PostAsJsonAsync("/api/users/refresh", new RefreshTokenDto(initialAuth!.RefreshToken));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var rotatedAuth = await response.Content.ReadFromJsonAsync<AuthResultDto>();
        rotatedAuth.Should().NotBeNull();
        rotatedAuth!.AccessToken.Should().NotBeNullOrWhiteSpace();
        rotatedAuth.RefreshToken.Should().NotBeNullOrWhiteSpace();
        rotatedAuth.RefreshToken.Should().NotBe(initialAuth.RefreshToken);
    }

    [Fact]
    public async Task UpdateProfile_AuthenticatedCustomer_ShouldPersistInDatabase()
    {
        var (authClient, userId) = await CreateAuthenticatedCustomerClientAsync("profile_test@example.com", "0905556677");

        var updateDto = new UpdateProfileDto("Nguyen Van Test", "789 Le Duan, District 1, HCMC");
        var response = await authClient.PutAsJsonAsync($"/api/users/{userId}/profile", updateDto);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Verify database update
        using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UsersDbContext>();
        var user = await db.Users.Include(u => u.CustomerProfile).FirstAsync(u => u.Id == UserId.From(userId));
        user.CustomerProfile.Should().NotBeNull();
        user.CustomerProfile!.FullName.Should().Be("Nguyen Van Test");
        user.CustomerProfile.Address.Should().Be("789 Le Duan, District 1, HCMC");
    }

    [Fact]
    public async Task UpdateProfile_UnverifiedCustomer_CanUpdateOwnProfile()
    {
        var (authClient, userId) = await CreateAuthenticatedCustomerClientAsync(
            "profile_unverified@example.com",
            "0905556680",
            verified: false);

        var response = await authClient.PutAsJsonAsync(
            $"/api/users/{userId}/profile",
            new UpdateProfileDto("Unverified Customer", "123 Test Street"));

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var profileResponse = await authClient.GetAsync($"/api/users/{userId}/profile");
        profileResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var profile = await profileResponse.Content.ReadFromJsonAsync<UserProfileDto>();
        profile!.FullName.Should().Be("Unverified Customer");
        profile.Address.Should().Be("123 Test Street");
    }

    [Fact]
    public async Task UpdateProfile_CustomerCannotUpdateAnotherCustomer()
    {
        var (customerClient, _) = await CreateAuthenticatedCustomerClientAsync(
            "profile_editor@example.com",
            "0905556681",
            verified: false);
        var (_, targetUserId) = await CreateAuthenticatedCustomerClientAsync(
            "profile_target@example.com",
            "0905556682",
            verified: false);

        var response = await customerClient.PutAsJsonAsync(
            $"/api/users/{targetUserId}/profile",
            new UpdateProfileDto("Changed by another user", "999 Test Street"));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task UpdateProfile_AdminCanUpdateAnotherCustomer()
    {
        var (_, targetUserId) = await CreateAuthenticatedCustomerClientAsync(
            "profile_admin_target@example.com",
            "0905556683",
            verified: false);
        var (adminClient, _) = await CreateAuthenticatedAdminClientAsync(
            "profile_admin@example.com",
            "0905556684");

        var response = await adminClient.PutAsJsonAsync(
            $"/api/users/{targetUserId}/profile",
            new UpdateProfileDto("Updated by Admin", "456 Admin Street"));

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);

        using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UsersDbContext>();
        var user = await db.Users.Include(u => u.CustomerProfile)
            .FirstAsync(u => u.Id == UserId.From(targetUserId));
        user.CustomerProfile!.FullName.Should().Be("Updated by Admin");
        user.CustomerProfile.Address.Should().Be("456 Admin Street");
    }

    [Fact]
    public async Task GetPublicProfile_AuthenticatedUserGetsOnlyPublicFields()
    {
        var (_, targetUserId) = await CreateAuthenticatedCustomerClientAsync(
            "public_profile_target@example.com",
            "0905556685",
            verified: false);
        var (viewerClient, _) = await CreateAuthenticatedCustomerClientAsync(
            "public_profile_viewer@example.com",
            "0905556686",
            verified: false);

        var anonymousResponse = await Client.GetAsync($"/api/users/{targetUserId}/public-profile");
        anonymousResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var response = await viewerClient.GetAsync($"/api/users/{targetUserId}/public-profile");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        json.RootElement.EnumerateObject().Select(property => property.Name)
            .Should().BeEquivalentTo("userId", "fullName");

        var profile = await response.Content.ReadFromJsonAsync<PublicUserProfileDto>();
        profile!.UserId.Should().Be(targetUserId);
        profile.FullName.Should().Be("Test Customer");
    }

    [Fact]
    public async Task GetMe_UnverifiedCustomer_ShouldReturnDatabaseBackedIdentityAndEmptyProfile()
    {
        var regResponse = await Client.PostAsJsonAsync(
            "/api/users/register",
            new RegisterUserDto("me_unverified@example.com", "0905112233", "SecurePassword123!", ""));
        regResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var authResult = await regResponse.Content.ReadFromJsonAsync<AuthResultDto>();
        authResult.Should().NotBeNull();

        using var authClient = Factory.CreateClient();
        authClient.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", authResult!.AccessToken);

        var meResponse = await authClient.GetAsync("/api/users/me");
        meResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var me = await meResponse.Content.ReadFromJsonAsync<CurrentUserDto>();
        me.Should().NotBeNull();
        me!.UserId.Should().Be(authResult.UserId);
        me.Email.Should().Be("me_unverified@example.com");
        me.Phone.Should().Be("+84905112233");
        me.FullName.Should().BeEmpty();
        me.Address.Should().BeEmpty();
        me.Role.Should().Be(UserRole.Customer.ToString());
        me.IsIdVerified.Should().BeFalse();
        me.IsDriverLicenseVerified.Should().BeFalse();
        me.IsVerified.Should().BeFalse();
    }

    [Fact]
    public async Task GetMe_AfterProfileUpdate_ShouldReturnLatestProfileFromDatabase()
    {
        var (authClient, userId) = await CreateAuthenticatedCustomerClientAsync("me_profile@example.com", "0905445566");

        var updateDto = new UpdateProfileDto("Nguyen Van Me", "456 Tran Hung Dao, District 5, HCMC");
        var updateResponse = await authClient.PutAsJsonAsync($"/api/users/{userId}/profile", updateDto);
        updateResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var meResponse = await authClient.GetAsync("/api/users/me");
        meResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var me = await meResponse.Content.ReadFromJsonAsync<CurrentUserDto>();

        var profileResponse = await authClient.GetAsync($"/api/users/{userId}/profile");
        profileResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var profile = await profileResponse.Content.ReadFromJsonAsync<UserProfileDto>();

        me.Should().NotBeNull();
        profile.Should().NotBeNull();
        me!.UserId.Should().Be(profile!.UserId);
        me.Email.Should().Be(profile.Email);
        me.Phone.Should().Be(profile.Phone);
        me.FullName.Should().Be("Nguyen Van Me").And.Be(profile.FullName);
        me.Address.Should().Be("456 Tran Hung Dao, District 5, HCMC").And.Be(profile.Address);
        me.Role.Should().Be(UserRole.Customer.ToString());
        me.IsIdVerified.Should().BeTrue();
        me.IsDriverLicenseVerified.Should().BeTrue();
        me.IsVerified.Should().BeTrue();
    }

    [Fact]
    public async Task Logout_ValidToken_ShouldImmediatelyRevokeAccessToken()
    {
        var regResponse = await Client.PostAsJsonAsync(
            "/api/users/register",
            new RegisterUserDto("logout_revoke@example.com", "0906667788", "SecurePassword123!", "Logout Revoke"));
        regResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var authResult = await regResponse.Content.ReadFromJsonAsync<AuthResultDto>();
        authResult.Should().NotBeNull();

        using var authClient = Factory.CreateClient();
        authClient.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", authResult!.AccessToken);

        var meBefore = await authClient.GetAsync("/api/users/me");
        meBefore.StatusCode.Should().Be(HttpStatusCode.OK);

        var logoutResponse = await authClient.PostAsJsonAsync(
            "/api/users/logout",
            new RefreshTokenDto(authResult.RefreshToken));
        logoutResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var meAfter = await authClient.GetAsync("/api/users/me");
        meAfter.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Ban_ActiveUser_ShouldImmediatelyInvalidateExistingAccessToken()
    {
        var (customerClient, customerId) = await CreateAuthenticatedCustomerClientAsync(
            "ban_revoke@example.com",
            "0907778899",
            verified: false);

        var meBefore = await customerClient.GetAsync("/api/users/me");
        meBefore.StatusCode.Should().Be(HttpStatusCode.OK);

        var (adminClient, _) = await CreateAuthenticatedAdminClientAsync(
            "ban_admin@example.com",
            "0908889900");

        var banResponse = await adminClient.PutAsync($"/api/users/{customerId}/ban", content: null);
        banResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var meAfter = await customerClient.GetAsync("/api/users/me");
        meAfter.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Login_MissingBody_ShouldReturn400BadRequestProblemDetails()
    {
        using var content = new StringContent(string.Empty, Encoding.UTF8, "application/json");

        var response = await Client.PostAsync("/api/users/login", content);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("status").GetInt32().Should().Be(400);
        body.RootElement.GetProperty("errorCode").GetString().Should().Be("request.missing_body");
    }

    [Fact]
    public async Task OwnerOnboarding_SubmitReviewAndApprove_ShouldPersistPrivateDocumentsAndRefreshRole()
    {
        var (customerClient, userId) = await CreateAuthenticatedCustomerClientAsync(
            "owner_onboarding@example.com",
            "0909112200");
        var initialOwnerRevenueResponse = await customerClient.GetAsync("/api/reporting/owner/revenue");
        initialOwnerRevenueResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("0102030405"), "taxCode");
        var pdf = new ByteArrayContent("%PDF-1.7 business registration"u8.ToArray());
        pdf.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(pdf, "files", "business-registration.pdf");

        var submitResponse = await customerClient.PostAsync("/api/users/me/owner-onboarding", form);
        submitResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        submitResponse.Headers.CacheControl?.NoStore.Should().BeTrue();

        var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };
        var submitted = await submitResponse.Content.ReadFromJsonAsync<OwnerOnboardingStatusDto>(jsonOptions);
        submitted.Should().NotBeNull();
        submitted!.ApprovalStatus.Should().Be(OwnerApprovalStatus.Pending);
        submitted.Documents.Should().ContainSingle();
        submitted.Documents[0].StorageKey.Should().StartWith($"owner-docs/{userId:N}/").And.EndWith(".pdf");
        submitted.Documents[0].AccessUrl.Should().Contain("/private/");

        var storage = Factory.Services.GetRequiredService<IImageStorage>()
            .Should().BeOfType<InMemoryImageStorage>().Subject;
        storage.Contains(submitted.Documents[0].StorageKey).Should().BeTrue();

        using (var scope = CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<UsersDbContext>();
            var user = await db.Users.FirstAsync(candidate => candidate.Id == UserId.From(userId));
            user.OwnerProfile.Should().NotBeNull();
            user.OwnerProfile!.BusinessDocKeys.Should().ContainSingle().Which.Should().Be(submitted.Documents[0].StorageKey);
        }

        var adminClient = (await CreateAuthenticatedAdminClientAsync(
            "owner_review_admin@example.com",
            "0909112201")).Client;
        var pendingResponse = await adminClient.GetAsync("/api/users/owner-onboarding/pending?page=1&pageSize=10");
        pendingResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        pendingResponse.Headers.CacheControl?.NoStore.Should().BeTrue();
        var pending = await pendingResponse.Content.ReadFromJsonAsync<PagedResult<PendingOwnerOnboardingDto>>(jsonOptions);
        pending.Should().NotBeNull();
        pending!.Items.Should().ContainSingle(item => item.UserId == userId);
        pending.Items.Single().Documents.Single().AccessUrl.Should().Contain("/private/");

        var reviewResponse = await adminClient.PutAsJsonAsync(
            $"/api/users/{userId}/owner-onboarding/review",
            new ReviewOwnerOnboardingDto(Approved: true));
        reviewResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var currentOwnerRevenueResponse = await customerClient.GetAsync("/api/reporting/owner/revenue");
        currentOwnerRevenueResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        using (var scope = CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<UsersDbContext>();
            var user = await db.Users.FirstAsync(candidate => candidate.Id == UserId.From(userId));
            user.Role.Should().Be(UserRole.Owner);
            user.OwnerProfile!.ApprovalStatus.Should().Be(OwnerApprovalStatus.Approved);
        }
    }

    [Fact]
    public async Task UploadIdentityDocument_PdfAndReplacement_ShouldPersistPdfKeyReturnSignedUrlAndDeleteOldAsset()
    {
        var (customerClient, _) = await CreateAuthenticatedCustomerClientAsync(
            "pdf_kyc@example.com",
            "0909112233",
            verified: false);

        using var firstForm = new MultipartFormDataContent();
        var firstPdfContent = new ByteArrayContent("%PDF-1.7 first cccd document"u8.ToArray());
        firstPdfContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        firstForm.Add(firstPdfContent, "file", "cccd-v1.pdf");

        var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        var firstResponse = await customerClient.PostAsync("/api/users/me/documents/CCCD", firstForm);
        firstResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var firstStatus = await firstResponse.Content.ReadFromJsonAsync<UserVerificationStatusDto>(jsonOptions);
        firstStatus.Should().NotBeNull();
        var firstDoc = firstStatus!.Documents.Should().ContainSingle(d => d.Type == DocumentType.CCCD).Subject;
        firstDoc.StorageKey.Should().EndWith(".pdf");
        firstDoc.AccessUrl.Should().NotBeNullOrWhiteSpace();

        var storage = Factory.Services.GetRequiredService<IImageStorage>().Should().BeOfType<InMemoryImageStorage>().Subject;
        storage.Contains(firstDoc.StorageKey).Should().BeTrue();

        using var secondForm = new MultipartFormDataContent();
        var secondPdfContent = new ByteArrayContent("%PDF-1.7 updated cccd document"u8.ToArray());
        secondPdfContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        secondForm.Add(secondPdfContent, "file", "cccd-v2.pdf");

        var secondResponse = await customerClient.PostAsync("/api/users/me/documents/CCCD", secondForm);
        secondResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var secondStatus = await secondResponse.Content.ReadFromJsonAsync<UserVerificationStatusDto>(jsonOptions);
        var secondDoc = secondStatus!.Documents.Should().ContainSingle(d => d.Type == DocumentType.CCCD).Subject;
        secondDoc.StorageKey.Should().EndWith(".pdf").And.NotBe(firstDoc.StorageKey);

        storage.Contains(firstDoc.StorageKey).Should().BeFalse("re-uploading a KYC document should clean up the previous storage asset");
        storage.Contains(secondDoc.StorageKey).Should().BeTrue();
    }

    [Fact]
    public async Task UploadAndSubmitMultipleGplxClasses_ShouldPersistBothA1AndB2InPostgres()
    {
        var (customerClient, _) = await CreateAuthenticatedCustomerClientAsync(
            "multi_gplx_int@example.com",
            "0909112244",
            verified: false);

        var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        var jpegHeader = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46 };

        using (var formA1 = new MultipartFormDataContent())
        {
            var img = new ByteArrayContent(jpegHeader);
            img.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            formA1.Add(img, "file", "gplx-a1.jpg");

            var respA1 = await customerClient.PostAsync("/api/users/me/documents/GPLX?licenseClass=A1", formA1);
            respA1.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using (var formB2 = new MultipartFormDataContent())
        {
            var img = new ByteArrayContent(jpegHeader);
            img.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            formB2.Add(img, "file", "gplx-b2.jpg");

            var respB2 = await customerClient.PostAsync("/api/users/me/documents/GPLX?licenseClass=B2", formB2);
            respB2.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var submitA1 = await customerClient.PostAsJsonAsync(
            "/api/users/me/verify-driver-license",
            new VerifyDriverLicenseDto("123456789012", LicenseClass.A1));
        submitA1.StatusCode.Should().Be(HttpStatusCode.OK);

        var submitB2 = await customerClient.PostAsJsonAsync(
            "/api/users/me/verify-driver-license",
            new VerifyDriverLicenseDto("123456789012", LicenseClass.B2));
        submitB2.StatusCode.Should().Be(HttpStatusCode.OK);

        var statusResp = await customerClient.GetAsync("/api/users/me/verification-status");
        statusResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var status = await statusResp.Content.ReadFromJsonAsync<UserVerificationStatusDto>(jsonOptions);
        status.Should().NotBeNull();
        status!.Documents.Where(d => d.Type == DocumentType.GPLX)
            .Select(d => d.LicenseClass)
            .Should().BeEquivalentTo(new LicenseClass?[] { LicenseClass.A1, LicenseClass.B2 });
    }
}
