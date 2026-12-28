using CarRental.Modules.Users.Errors;
using CarRental.BuildingBlocks.Auth;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Messaging;
using CarRental.BuildingBlocks.Redis;
using CarRental.BuildingBlocks.Storage;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Users.Contracts;
using CarRental.Modules.Users.Contracts.Dtos;
using CarRental.Modules.Users.Contracts.Enums;
using CarRental.Modules.Users.Contracts.Events;
using CarRental.Modules.Users.Data;
using CarRental.Modules.Users.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CarRental.Modules.Users.Services;

public class UsersApiService : IUsersApi
{
    private readonly UsersDbContext _dbContext;
    private readonly PasswordHasher<object> _passwordHasher;
    private readonly ITokenService _tokenService;
    private readonly JwtOptions _jwtOptions;
    private readonly TimeProvider _clock;
    private readonly IImageStorage _imageStorage;
    private readonly ILogger<UsersApiService> _logger;
    private readonly ITokenRevocationStore? _tokenRevocationStore;
    private readonly ICacheService? _cacheService;
    private readonly IEventOutbox? _eventOutbox;
    private readonly IOAuthTokenValidator? _oauthValidator;

    private static readonly TimeSpan EmailVerificationTtl = TimeSpan.FromHours(24);
    private static readonly TimeSpan PasswordResetTtl = TimeSpan.FromMinutes(30);

    public UsersApiService(
        UsersDbContext dbContext,
        PasswordHasher<object> passwordHasher,
        ITokenService tokenService,
        IOptions<JwtOptions> jwtOptions,
        TimeProvider clock,
        IImageStorage imageStorage,
        ILogger<UsersApiService> logger,
        ITokenRevocationStore? tokenRevocationStore = null,
        ICacheService? cacheService = null,
        IEventOutbox? eventOutbox = null,
        IOAuthTokenValidator? oauthValidator = null)
    {
        _dbContext = dbContext;
        _passwordHasher = passwordHasher;
        _tokenService = tokenService;
        _jwtOptions = jwtOptions.Value;
        _clock = clock;
        _imageStorage = imageStorage;
        _logger = logger;
        _tokenRevocationStore = tokenRevocationStore;
        _cacheService = cacheService;
        _eventOutbox = eventOutbox;
        _oauthValidator = oauthValidator;
    }

    public async Task<Result<BookingEligibilityDto>> GetBookingEligibilityAsync(Guid userId, CancellationToken ct = default)
    {
        var userIdValue = UserId.From(userId);
        var user = await _dbContext.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userIdValue, ct);
        if (user is null)
            return Result.Failure<BookingEligibilityDto>(UsersErrors.NotFound);
        return Result.Success(user.GetBookingEligibility());
    }

    public async Task<Result<UserContactDto>> GetContactAsync(Guid userId, CancellationToken ct = default)
    {
        var userIdValue = UserId.From(userId);
        var user = await _dbContext.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userIdValue, ct);
        if (user is null)
            return Result.Failure<UserContactDto>(UsersErrors.NotFound);
        var fullName = user.CustomerProfile?.FullName ?? string.Empty;
        return Result.Success(new UserContactDto(user.Id.Value, user.Email, user.Phone ?? string.Empty, fullName));
    }

    public async Task<Result<CurrentUserDto>> GetCurrentUserAsync(Guid userId, CancellationToken ct = default)
    {
        var userIdValue = UserId.From(userId);
        var user = await _dbContext.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userIdValue, ct);
        if (user is null)
            return Result.Failure<CurrentUserDto>(UsersErrors.NotFound);

        return Result.Success(new CurrentUserDto(
            user.Id.Value,
            user.Email,
            user.Phone ?? string.Empty,
            user.CustomerProfile?.FullName ?? string.Empty,
            user.CustomerProfile?.Address ?? string.Empty,
            user.Role.ToString(),
            user.IsIdVerified,
            user.IsDriverLicenseVerified,
            user.IsVerified,
            user.EmailVerified,
            user.HasPassword,
            user.Status.ToString()));
    }

    public async Task<Result<UserProfileDto>> GetProfileAsync(Guid userId, CancellationToken ct = default)
    {
        var userIdValue = UserId.From(userId);
        var user = await _dbContext.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userIdValue, ct);
        if (user is null)
            return Result.Failure<UserProfileDto>(UsersErrors.NotFound);

        return Result.Success(new UserProfileDto(
            user.Id.Value,
            user.Email,
            user.Phone ?? string.Empty,
            user.CustomerProfile?.FullName ?? string.Empty,
            user.CustomerProfile?.Address ?? string.Empty));
    }

    public async Task<Result<PublicUserProfileDto>> GetPublicProfileAsync(Guid userId, CancellationToken ct = default)
    {
        var userIdValue = UserId.From(userId);
        var user = await _dbContext.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userIdValue, ct);
        if (user is null)
            return Result.Failure<PublicUserProfileDto>(UsersErrors.NotFound);

        return Result.Success(new PublicUserProfileDto(
            user.Id.Value,
            user.CustomerProfile?.FullName ?? string.Empty));
    }

    public async Task<Result<AuthResultDto>> RegisterAsync(RegisterUserDto dto, CancellationToken ct = default)
    {
        var contactValidation = User.ValidateRegistrationContact(dto.Email, dto.Phone);
        if (contactValidation.IsFailure)
            return Result.Failure<AuthResultDto>(contactValidation.Error);

        var passwordValidation = User.ValidatePasswordStrength(dto.Password);
        if (passwordValidation.IsFailure)
            return Result.Failure<AuthResultDto>(passwordValidation.Error);

        var normalizedEmail = dto.Email.Trim().ToLowerInvariant();
        var normalizedPhone = PhoneNumber.Create(dto.Phone).Value.E164;
        var exists = await _dbContext.Users.AnyAsync(u => u.Email == normalizedEmail || u.Phone == normalizedPhone, ct);
        if (exists)
            return Result.Failure<AuthResultDto>(UsersErrors.Duplicate);

        var passwordHash = _passwordHasher.HashPassword(new object(), dto.Password);
        var createResult = User.Register(normalizedEmail, normalizedPhone, passwordHash);
        if (createResult.IsFailure)
            return Result.Failure<AuthResultDto>(createResult.Error);

        var user = createResult.Value;
        await _dbContext.Users.AddAsync(user, ct);
        // Set full name if provided
        if (!string.IsNullOrWhiteSpace(dto.FullName))
        {
            var profileResult = user.UpdateProfile(dto.FullName, string.Empty);
            if (profileResult.IsFailure)
                return Result.Failure<AuthResultDto>(profileResult.Error);
        }

        var (rawToken, tokenEntity) = CreateActionTokenEntity(user.Id, UserActionTokenType.EmailVerification, EmailVerificationTtl);
        await _dbContext.UserActionTokens.AddAsync(tokenEntity, ct);
        try
        {
            if (_eventOutbox is not null)
            {
                await _eventOutbox.SaveChangesAndPublishAsync(
                    _dbContext,
                    new EmailVerificationRequestedIntegrationEvent(
                        Guid.CreateVersion7(),
                        _clock.GetUtcNow(),
                        user.Id.Value,
                        user.Email,
                        user.CustomerProfile?.FullName ?? string.Empty,
                        rawToken,
                        tokenEntity.ExpiresAt),
                    ct);
            }
            else
            {
                await _dbContext.SaveChangesAsync(ct);
            }
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            return Result.Failure<AuthResultDto>(UsersErrors.Duplicate);
        }

        return await IssueTokensAsync(user, null, ct);
    }

    public async Task<Result<AuthResultDto>> LoginAsync(LoginUserDto dto, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(dto.Identifier) || string.IsNullOrWhiteSpace(dto.Password))
            return Result.Failure<AuthResultDto>(UsersErrors.CredentialsRequired);

        var identifier = dto.Identifier.Trim();
        var normalizedEmail = identifier.ToLowerInvariant();
        var normalizedPhone = PhoneNumber.Create(identifier) is { IsSuccess: true } phoneRes
            ? phoneRes.Value.E164
            : identifier;

        var user = await _dbContext.Users.FirstOrDefaultAsync(
            u => u.Email == normalizedEmail || u.Phone == normalizedPhone || u.Phone == identifier,
            ct);
        if (user is null)
            return Result.Failure<AuthResultDto>(UsersErrors.InvalidCredentials);
        var authenticationResult = user.EnsureCanAuthenticate();
        if (authenticationResult.IsFailure)
            return Result.Failure<AuthResultDto>(authenticationResult.Error);
        if (string.IsNullOrWhiteSpace(user.PasswordHash))
            return Result.Failure<AuthResultDto>(UsersErrors.InvalidCredentials);

        var verification = _passwordHasher.VerifyHashedPassword(new object(), user.PasswordHash, dto.Password);
        if (verification == PasswordVerificationResult.Failed)
            return Result.Failure<AuthResultDto>(UsersErrors.InvalidCredentials);

        return await IssueTokensAsync(user, null, ct);
    }

    public async Task<Result<AuthResultDto>> RefreshAsync(string refreshToken, string? deviceInfo = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
            return Result.Failure<AuthResultDto>(UsersErrors.RefreshTokenRequired);

        var now = _clock.GetUtcNow();
        var hash = _tokenService.HashRefreshToken(refreshToken);
        var existing = await _dbContext.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (existing is null)
            return Result.Failure<AuthResultDto>(UsersErrors.RefreshTokenExpired);

        if (existing.RevokedAt is not null)
        {
            var activeTokens = await _dbContext.RefreshTokens
                .Where(t => t.UserId == existing.UserId && t.RevokedAt == null && t.ExpiresAt > now)
                .ToListAsync(ct);
            foreach (var token in activeTokens)
            {
                token.Revoke(null, now);
            }
            if (activeTokens.Count > 0)
                await _dbContext.SaveChangesAsync(ct);

            return Result.Failure<AuthResultDto>(UsersErrors.RefreshTokenExpired);
        }

        if (!existing.IsActiveAt(now))
            return Result.Failure<AuthResultDto>(UsersErrors.RefreshTokenExpired);

        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == existing.UserId, ct);
        if (user is null)
            return Result.Failure<AuthResultDto>(UsersErrors.RefreshTokenInvalid);
        if (user.EnsureCanAuthenticate().IsFailure)
            return Result.Failure<AuthResultDto>(UsersErrors.RefreshTokenInvalid);

        return await IssueTokensAsync(user, existing, ct, deviceInfo);
    }

    public Task<Result> LogoutAsync(string refreshToken, CancellationToken ct = default)
        => LogoutAsync(Guid.Empty, refreshToken, null, null, ct);

    public Task<Result> LogoutAsync(
        string refreshToken,
        string? accessTokenJti,
        DateTimeOffset? accessTokenExpiresAt,
        CancellationToken ct = default)
        => LogoutAsync(Guid.Empty, refreshToken, accessTokenJti, accessTokenExpiresAt, ct);

    public async Task<Result> LogoutAsync(
        Guid actorId,
        string refreshToken,
        string? accessTokenJti,
        DateTimeOffset? accessTokenExpiresAt,
        CancellationToken ct = default)
    {
        var now = _clock.GetUtcNow();

        if (!string.IsNullOrWhiteSpace(refreshToken))
        {
            var hash = _tokenService.HashRefreshToken(refreshToken);
            var existing = await _dbContext.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
            if (existing is not null)
            {
                if (actorId != Guid.Empty && existing.UserId.Value != actorId)
                    return Result.Failure(UsersErrors.Forbidden);

                if (existing.IsActiveAt(now))
                {
                    var revokeResult = existing.Revoke(null, now);
                    if (revokeResult.IsFailure)
                        return revokeResult;
                    await _dbContext.SaveChangesAsync(ct);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(accessTokenJti) && _tokenRevocationStore is not null)
        {
            var remaining = accessTokenExpiresAt.HasValue
                ? accessTokenExpiresAt.Value - now + TimeSpan.FromSeconds(30)
                : TimeSpan.FromMinutes(_jwtOptions.AccessTokenMinutes);

            if (remaining > TimeSpan.Zero)
                await _tokenRevocationStore.RevokeJtiAsync(accessTokenJti, remaining, ct);
        }

        return Result.Success();
    }

    private async Task<Result<AuthResultDto>> IssueTokensAsync(
        User user,
        RefreshToken? replacedToken,
        CancellationToken ct,
        string? deviceInfo = null)
    {
        var access = _tokenService.CreateAccessToken(user);
        var refresh = _tokenService.CreateRefreshToken();
        var refreshEntity = new RefreshToken(
            Guid.CreateVersion7(),
            user.Id,
            refresh.Hash,
            refresh.ExpiresAt,
            deviceInfo,
            _clock.GetUtcNow());

        if (replacedToken is not null)
        {
            var revokeResult = replacedToken.Revoke(refreshEntity.Id, _clock.GetUtcNow());
            if (revokeResult.IsFailure)
                return Result.Failure<AuthResultDto>(revokeResult.Error);
        }

        await _dbContext.RefreshTokens.AddAsync(refreshEntity, ct);
        await _dbContext.SaveChangesAsync(ct);
        return Result.Success(new AuthResultDto(
            user.Id.Value,
            access.Token,
            access.ExpiresAt,
            refresh.Token,
            refresh.ExpiresAt));
    }

    public async Task<Result> UpdateProfileAsync(Guid userId, UpdateProfileDto dto, CancellationToken ct = default)
    {
        var userIdValue = UserId.From(userId);
        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == userIdValue, ct);
        if (user is null)
            return Result.Failure(UsersErrors.NotFound);

        var result = user.UpdateProfile(dto.FullName, dto.Address);
        if (result.IsFailure)
            return result;

        await _dbContext.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> BanAsync(Guid userId, Guid adminId, CancellationToken ct = default)
    {
        var userIdValue = UserId.From(userId);
        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == userIdValue, ct);
        if (user is null)
            return Result.Failure(UsersErrors.NotFound);

        var result = user.Ban(adminId, "Banned by admin");
        if (result.IsFailure)
            return result;

        var now = _clock.GetUtcNow();
        var activeRefreshTokens = await _dbContext.RefreshTokens
            .Where(t => t.UserId == userIdValue && t.RevokedAt == null && t.ExpiresAt > now)
            .ToListAsync(ct);
        foreach (var rt in activeRefreshTokens)
        {
            rt.Revoke(null, now);
        }

        await _dbContext.SaveChangesAsync(ct);

        if (_tokenRevocationStore is not null)
        {
            var cutoffTtl = TimeSpan.FromMinutes(_jwtOptions.AccessTokenMinutes) + TimeSpan.FromMinutes(1);
            await _tokenRevocationStore.SetTokensValidAfterAsync(userId, now, cutoffTtl, ct);
        }

        if (_cacheService is not null)
            await _cacheService.RemoveAsync(UserAuthCacheKeys.AuthSnapshot(userId), ct);

        return Result.Success();
    }

    public async Task<Result> UnbanAsync(Guid userId, Guid adminId, CancellationToken ct = default)
    {
        var userIdValue = UserId.From(userId);
        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == userIdValue, ct);
        if (user is null)
            return Result.Failure(UsersErrors.NotFound);

        var result = user.Unban(adminId);
        if (result.IsFailure)
            return result;

        await _dbContext.SaveChangesAsync(ct);

        if (_cacheService is not null)
            await _cacheService.RemoveAsync(UserAuthCacheKeys.AuthSnapshot(userId), ct);

        return Result.Success();
    }

    public async Task<Result<PagedResult<AdminUserDto>>> GetAllUsersAsync(
        int page = 1,
        int pageSize = 10,
        string? search = null,
        string? role = null,
        string? status = null,
        CancellationToken ct = default)
    {
        var normalizedPage = page < 1 ? 1 : page;
        var normalizedPageSize = pageSize <= 0 ? 10 : Math.Min(pageSize, 100);

        var query = _dbContext.Users.AsNoTracking();
        var isNpgsql = _dbContext.Database.IsNpgsql();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = isNpgsql
                ? query.Where(u =>
                    EF.Functions.ILike(u.Email, $"%{term}%") ||
                    (u.Phone != null && EF.Functions.ILike(u.Phone, $"%{term}%")) ||
                    (u.CustomerProfile != null && EF.Functions.ILike(u.CustomerProfile.FullName, $"%{term}%")))
                : query.Where(u =>
                    u.Email.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    (u.Phone != null && u.Phone.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                    (u.CustomerProfile != null && u.CustomerProfile.FullName.Contains(term, StringComparison.OrdinalIgnoreCase)));
        }

        if (!string.IsNullOrWhiteSpace(role) && Enum.TryParse<UserRole>(role.Trim(), ignoreCase: true, out var parsedRole))
        {
            query = query.Where(u => u.Role == parsedRole);
        }
        else if (!string.IsNullOrWhiteSpace(role))
        {
            return Result.Success(new PagedResult<AdminUserDto>([], 0, normalizedPage, normalizedPageSize));
        }

        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<UserStatus>(status.Trim(), ignoreCase: true, out var parsedStatus))
        {
            query = query.Where(u => u.Status == parsedStatus);
        }
        else if (!string.IsNullOrWhiteSpace(status))
        {
            return Result.Success(new PagedResult<AdminUserDto>([], 0, normalizedPage, normalizedPageSize));
        }

        var ordered = query.OrderBy(u => u.Email);
        var totalCount = await ordered.CountAsync(ct);
        var pagedUsers = await ordered
            .Skip((normalizedPage - 1) * normalizedPageSize)
            .Take(normalizedPageSize)
            .ToListAsync(ct);

        var items = pagedUsers.Select(MapToAdminUserDto).ToList();
        return Result.Success(new PagedResult<AdminUserDto>(items, totalCount, normalizedPage, normalizedPageSize));
    }

    public async Task<Result<UserVerificationStatusDto>> GetVerificationStatusAsync(Guid userId, CancellationToken ct = default)
    {
        var userIdValue = UserId.From(userId);
        var user = await _dbContext.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userIdValue, ct);
        if (user is null)
            return Result.Failure<UserVerificationStatusDto>(UsersErrors.NotFound);

        return Result.Success(MapToVerificationStatusDto(user));
    }

    public async Task<Result<UserVerificationStatusDto>> VerifyIdAsync(Guid userId, VerifyIdDocumentDto? dto = null, CancellationToken ct = default)
    {
        var userIdValue = UserId.From(userId);
        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == userIdValue, ct);
        if (user is null)
            return Result.Failure<UserVerificationStatusDto>(UsersErrors.NotFound);

        var documentNumberResult = IdentityDocument.ValidateNumber(DocumentType.CCCD, dto?.DocumentNumber);
        if (documentNumberResult.IsFailure)
            return Result.Failure<UserVerificationStatusDto>(documentNumberResult.Error);

        if (!IsValidUserStorageKey(userId, dto?.StorageKey))
            return Result.Failure<UserVerificationStatusDto>(UsersErrors.InvalidDocument);

        var previousStorageKey = user.FindMatchingDocument(DocumentType.CCCD)?.StorageKey;

        var documentResult = user.SubmitIdentityDocument(DocumentType.CCCD, dto?.StorageKey, documentNumber: dto?.DocumentNumber);
        if (documentResult.IsFailure)
            return Result.Failure<UserVerificationStatusDto>(documentResult.Error);

        var profileResult = user.UpdateVerificationProfile(dto?.FullName, dto?.Address);
        if (profileResult.IsFailure)
            return Result.Failure<UserVerificationStatusDto>(profileResult.Error);

        await _dbContext.SaveChangesAsync(ct);

        if (_cacheService is not null)
            await _cacheService.RemoveAsync(UserAuthCacheKeys.AuthSnapshot(userId), ct);

        if (!string.IsNullOrWhiteSpace(dto?.StorageKey)
            && !string.IsNullOrWhiteSpace(previousStorageKey)
            && !string.Equals(previousStorageKey, dto.StorageKey.Trim(), StringComparison.Ordinal))
        {
            _ = await _imageStorage.DeleteAsync(previousStorageKey, StorageVisibility.Private, CancellationToken.None);
        }

        return Result.Success(MapToVerificationStatusDto(user));
    }

    public async Task<Result<UserVerificationStatusDto>> VerifyDriverLicenseAsync(Guid userId, VerifyDriverLicenseDto? dto = null, CancellationToken ct = default)
    {
        var userIdValue = UserId.From(userId);
        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == userIdValue, ct);
        if (user is null)
            return Result.Failure<UserVerificationStatusDto>(UsersErrors.NotFound);

        var licenseNumberResult = IdentityDocument.ValidateNumber(
            DocumentType.GPLX,
            dto?.LicenseNumber,
            dto?.LicenseClass);
        if (licenseNumberResult.IsFailure)
            return Result.Failure<UserVerificationStatusDto>(licenseNumberResult.Error);

        if (!IsValidUserStorageKey(userId, dto?.StorageKey))
            return Result.Failure<UserVerificationStatusDto>(UsersErrors.InvalidDocument);

        var previousStorageKey = user.FindMatchingDocument(DocumentType.GPLX, dto?.LicenseClass)?.StorageKey;

        var documentResult = user.SubmitIdentityDocument(DocumentType.GPLX, dto?.StorageKey, dto?.LicenseClass, dto?.LicenseNumber);
        if (documentResult.IsFailure)
            return Result.Failure<UserVerificationStatusDto>(documentResult.Error);

        await _dbContext.SaveChangesAsync(ct);

        if (_cacheService is not null)
            await _cacheService.RemoveAsync(UserAuthCacheKeys.AuthSnapshot(userId), ct);

        if (!string.IsNullOrWhiteSpace(dto?.StorageKey)
            && !string.IsNullOrWhiteSpace(previousStorageKey)
            && !string.Equals(previousStorageKey, dto.StorageKey.Trim(), StringComparison.Ordinal))
        {
            _ = await _imageStorage.DeleteAsync(previousStorageKey, StorageVisibility.Private, CancellationToken.None);
        }

        return Result.Success(MapToVerificationStatusDto(user));
    }

    private static bool IsValidUserStorageKey(Guid userId, string? storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey))
            return true;

        var trimmed = storageKey.Trim();
        if (trimmed.Contains("..", StringComparison.Ordinal) || trimmed.Contains('\\', StringComparison.Ordinal))
            return false;

        var expectedPrefix = $"identity/{userId:N}/";
        return trimmed.StartsWith(expectedPrefix, StringComparison.Ordinal)
            && trimmed.Length > expectedPrefix.Length;
    }

    public async Task<Result<UserVerificationStatusDto>> ReviewIdentityDocumentAsync(
        Guid userId,
        Guid documentId,
        Guid adminId,
        ReviewIdentityDocumentDto dto,
        CancellationToken ct = default)
    {
        var userIdValue = UserId.From(userId);
        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == userIdValue, ct);
        if (user is null)
            return Result.Failure<UserVerificationStatusDto>(UsersErrors.NotFound);

        var verifyResult = user.VerifyDocument(documentId, adminId, dto.Approved, dto.RejectReason?.Trim());
        if (verifyResult.IsFailure)
            return Result.Failure<UserVerificationStatusDto>(verifyResult.Error);

        await _dbContext.SaveChangesAsync(ct);

        if (_cacheService is not null)
            await _cacheService.RemoveAsync(UserAuthCacheKeys.AuthSnapshot(userId), ct);

        return Result.Success(MapToVerificationStatusDto(user));
    }

    public async Task<Result<PagedResult<PendingVerificationDto>>> GetPendingVerificationsAsync(
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 100)
        {
            return Result.Failure<PagedResult<PendingVerificationDto>>(
                Error.Validation("users.invalid_paging", "Page must be >= 1 and pageSize must be between 1 and 100."));
        }

        var query = _dbContext.Users
            .AsNoTracking()
            .IgnoreAutoIncludes()
            .SelectMany(
                user => user.IdentityDocuments.Where(document =>
                    document.VerificationStatus == DocumentVerificationStatus.Pending),
                (user, document) => new
                {
                    UserId = user.Id.Value,
                    user.Email,
                    user.Phone,
                    FullName = user.CustomerProfile == null ? string.Empty : user.CustomerProfile.FullName,
                    DocumentId = document.Id,
                    document.Type,
                    document.StorageKey,
                    document.VerificationStatus,
                    document.LicenseClass,
                    document.DocumentNumber
                });

        var totalCount = await query.CountAsync(ct);
        var pendingDocuments = await query
            .OrderBy(item => item.Email)
            .ThenBy(item => item.DocumentId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(item => new PendingVerificationDto(
                item.UserId,
                item.Email,
                item.Phone ?? string.Empty,
                item.FullName,
                item.DocumentId,
                item.Type,
                item.StorageKey,
                item.VerificationStatus,
                null,
                item.LicenseClass,
                item.DocumentNumber))
            .ToListAsync(ct);

        var items = pendingDocuments.Select(document =>
        {
            var urlResult = _imageStorage.GetUrl(
                document.StorageKey,
                StorageVisibility.Private,
                TimeSpan.FromMinutes(15));
            return document with { AccessUrl = urlResult.IsSuccess ? urlResult.Value : null };
        }).ToList();

        return Result.Success(new PagedResult<PendingVerificationDto>(items, totalCount, page, pageSize));
    }

    public async Task<Result<OwnerOnboardingStatusDto>> SubmitOwnerOnboardingAsync(
        Guid userId,
        string taxCode,
        IReadOnlyList<OwnerDocumentUpload> documents,
        CancellationToken ct = default)
    {
        if (documents is null)
            return Result.Failure<OwnerOnboardingStatusDto>(UsersErrors.InvalidOwnerDocuments);

        if (documents.Count > 5)
            return Result.Failure<OwnerOnboardingStatusDto>(UsersErrors.OwnerDocumentsLimitExceeded);

        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == UserId.From(userId), ct);
        if (user is null)
            return Result.Failure<OwnerOnboardingStatusDto>(UsersErrors.NotFound);

        var validationResult = user.ValidateOwnerOnboardingSubmission(taxCode);
        if (validationResult.IsFailure)
            return Result.Failure<OwnerOnboardingStatusDto>(validationResult.Error);

        var previousKeys = user.OwnerProfile?.BusinessDocKeys.ToArray() ?? Array.Empty<string>();
        var uploadedKeys = new List<string>(documents.Count);

        foreach (var document in documents)
        {
            var uploadResult = await _imageStorage.UploadAsync(
                new UploadRequest(
                    document.Content,
                    document.FileName,
                    document.ContentType,
                    $"owner-docs/{userId:N}",
                    StorageVisibility.Private,
                    AllowPdf: true),
                ct);

            if (uploadResult.IsFailure)
            {
                await DeleteOwnerDocumentsAsync(userId, uploadedKeys);
                return Result.Failure<OwnerOnboardingStatusDto>(uploadResult.Error);
            }

            uploadedKeys.Add(uploadResult.Value.StorageKey);
        }

        var submitResult = user.SubmitOwnerOnboarding(taxCode, uploadedKeys);
        if (submitResult.IsFailure)
        {
            await DeleteOwnerDocumentsAsync(userId, uploadedKeys);
            return Result.Failure<OwnerOnboardingStatusDto>(submitResult.Error);
        }

        var responseResult = MapOwnerOnboardingStatus(user);
        if (responseResult.IsFailure)
        {
            await DeleteOwnerDocumentsAsync(userId, uploadedKeys);
            return responseResult;
        }

        try
        {
            await _dbContext.SaveChangesAsync(ct);
        }
        catch
        {
            await DeleteOwnerDocumentsAsync(userId, uploadedKeys);
            throw;
        }

        var removedKeys = previousKeys.Except(uploadedKeys, StringComparer.Ordinal);
        await DeleteOwnerDocumentsAsync(userId, removedKeys);

        return responseResult;
    }

    public async Task<Result<OwnerOnboardingStatusDto>> GetOwnerOnboardingStatusAsync(
        Guid userId,
        CancellationToken ct = default)
    {
        var user = await _dbContext.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == UserId.From(userId), ct);
        if (user is null)
            return Result.Failure<OwnerOnboardingStatusDto>(UsersErrors.NotFound);
        if (user.OwnerProfile is null)
            return Result.Failure<OwnerOnboardingStatusDto>(UsersErrors.OwnerOnboardingNotFound);

        return MapOwnerOnboardingStatus(user);
    }

    public async Task<Result<PagedResult<PendingOwnerOnboardingDto>>> GetPendingOwnerOnboardingsAsync(
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 100)
        {
            return Result.Failure<PagedResult<PendingOwnerOnboardingDto>>(
                Error.Validation("users.invalid_paging", "Page must be >= 1 and pageSize must be between 1 and 100."));
        }

        var query = _dbContext.Users
            .AsNoTracking()
            .IgnoreAutoIncludes()
            .Where(user => user.OwnerProfile != null
                && user.OwnerProfile.ApprovalStatus == OwnerApprovalStatus.Pending);

        var totalCount = await query.CountAsync(ct);
        var applications = await query
            .Include(user => user.OwnerProfile)
            .Include(user => user.CustomerProfile)
            .OrderBy(user => user.Email)
            .ThenBy(user => user.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var items = new List<PendingOwnerOnboardingDto>(applications.Count);
        foreach (var user in applications)
        {
            var ownerProfile = user.OwnerProfile!;
            var documentsResult = MapOwnerDocuments(ownerProfile.BusinessDocKeys, TimeSpan.FromMinutes(15));
            if (documentsResult.IsFailure)
                return Result.Failure<PagedResult<PendingOwnerOnboardingDto>>(documentsResult.Error);

            items.Add(new PendingOwnerOnboardingDto(
                user.Id.Value,
                user.Email,
                user.Phone ?? string.Empty,
                user.CustomerProfile?.FullName ?? string.Empty,
                ownerProfile.TaxCode,
                ownerProfile.ApprovalStatus,
                documentsResult.Value));
        }

        return Result.Success(new PagedResult<PendingOwnerOnboardingDto>(items, totalCount, page, pageSize));
    }

    public async Task<Result<OwnerOnboardingStatusDto>> ReviewOwnerOnboardingAsync(
        Guid userId,
        Guid adminId,
        ReviewOwnerOnboardingDto dto,
        CancellationToken ct = default)
    {
        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == UserId.From(userId), ct);
        if (user is null)
            return Result.Failure<OwnerOnboardingStatusDto>(UsersErrors.NotFound);

        var reviewResult = dto.Approved
            ? user.ApproveOwner(adminId)
            : user.RejectOwner(adminId, dto.RejectReason ?? string.Empty);
        if (reviewResult.IsFailure)
            return Result.Failure<OwnerOnboardingStatusDto>(reviewResult.Error);

        var responseResult = MapOwnerOnboardingStatus(user);
        if (responseResult.IsFailure)
            return responseResult;

        await _dbContext.SaveChangesAsync(ct);

        if (_cacheService is not null)
            await _cacheService.RemoveAsync(UserAuthCacheKeys.AuthSnapshot(userId), ct);

        return responseResult;
    }

    private Result<OwnerOnboardingStatusDto> MapOwnerOnboardingStatus(User user)
    {
        if (user.OwnerProfile is null)
            return Result.Failure<OwnerOnboardingStatusDto>(UsersErrors.OwnerOnboardingNotFound);

        var documentsResult = MapOwnerDocuments(user.OwnerProfile.BusinessDocKeys, TimeSpan.FromMinutes(5));
        if (documentsResult.IsFailure)
            return Result.Failure<OwnerOnboardingStatusDto>(documentsResult.Error);

        return Result.Success(new OwnerOnboardingStatusDto(
            user.Id.Value,
            user.OwnerProfile.TaxCode,
            user.OwnerProfile.ApprovalStatus,
            user.OwnerProfile.RejectReason,
            documentsResult.Value));
    }

    private Result<IReadOnlyList<OwnerDocumentDto>> MapOwnerDocuments(
        IReadOnlyList<string> storageKeys,
        TimeSpan signedUrlLifetime)
    {
        var documents = new List<OwnerDocumentDto>(storageKeys.Count);
        foreach (var storageKey in storageKeys)
        {
            var urlResult = _imageStorage.GetUrl(
                storageKey,
                StorageVisibility.Private,
                signedUrlLifetime);
            if (urlResult.IsFailure)
                return Result.Failure<IReadOnlyList<OwnerDocumentDto>>(urlResult.Error);

            documents.Add(new OwnerDocumentDto(storageKey, urlResult.Value));
        }

        return Result.Success<IReadOnlyList<OwnerDocumentDto>>(documents);
    }

    private async Task DeleteOwnerDocumentsAsync(Guid userId, IEnumerable<string> storageKeys)
    {
        foreach (var storageKey in storageKeys)
        {
            var deleteResult = await _imageStorage.DeleteAsync(
                storageKey,
                StorageVisibility.Private,
                CancellationToken.None);
            if (deleteResult.IsFailure)
            {
                _logger.LogError(
                    "Could not delete owner onboarding document for user {UserId}. Storage error: {ErrorCode}",
                    userId,
                    deleteResult.Error.Code);
            }
        }
    }

    public Task<Result<UserVerificationStatusDto>> UploadIdentityDocumentAsync(
        Guid userId,
        DocumentType type,
        Stream content,
        string fileName,
        string contentType,
        CancellationToken ct = default) =>
        UploadIdentityDocumentAsync(userId, type, content, fileName, contentType, licenseClass: null, ct);

    public async Task<Result<UserVerificationStatusDto>> UploadIdentityDocumentAsync(
        Guid userId,
        DocumentType type,
        Stream content,
        string fileName,
        string contentType,
        LicenseClass? licenseClass,
        CancellationToken ct = default)
    {
        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == UserId.From(userId), ct);
        if (user is null)
            return Result.Failure<UserVerificationStatusDto>(UsersErrors.NotFound);

        if (type == DocumentType.GPLX && licenseClass.HasValue && !Enum.IsDefined(licenseClass.Value))
            return Result.Failure<UserVerificationStatusDto>(UsersErrors.InvalidLicenseClass);

        var previousStorageKey = user.FindMatchingDocument(type, type == DocumentType.GPLX ? licenseClass : null)?.StorageKey;

        var uploadResult = await _imageStorage.UploadAsync(
            new UploadRequest(
                content,
                fileName,
                contentType,
                $"identity/{userId:N}",
                StorageVisibility.Private,
                AllowPdf: true),
            ct);
        if (uploadResult.IsFailure)
            return Result.Failure<UserVerificationStatusDto>(uploadResult.Error);

        var addResult = user.AddIdentityDocument(type, uploadResult.Value.StorageKey, licenseClass);
        if (addResult.IsFailure)
        {
            await _imageStorage.DeleteAsync(uploadResult.Value.StorageKey, StorageVisibility.Private, CancellationToken.None);
            return Result.Failure<UserVerificationStatusDto>(addResult.Error);
        }

        await _dbContext.SaveChangesAsync(ct);

        if (_cacheService is not null)
            await _cacheService.RemoveAsync(UserAuthCacheKeys.AuthSnapshot(userId), ct);

        if (!string.IsNullOrWhiteSpace(previousStorageKey)
            && !string.Equals(previousStorageKey, uploadResult.Value.StorageKey, StringComparison.Ordinal))
        {
            _ = await _imageStorage.DeleteAsync(previousStorageKey, StorageVisibility.Private, CancellationToken.None);
        }

        return Result.Success(MapToVerificationStatusDto(user));
    }

    private IdentityDocumentDto MapToDocumentDto(IdentityDocument doc)
    {
        var urlResult = _imageStorage.GetUrl(
            doc.StorageKey,
            StorageVisibility.Private,
            TimeSpan.FromMinutes(5));

        return new(
            doc.Id,
            doc.Type,
            doc.StorageKey,
            doc.VerificationStatus,
            doc.RejectReason,
            urlResult.IsSuccess ? urlResult.Value : null,
            doc.LicenseClass,
            doc.DocumentNumber);
    }

    private UserVerificationStatusDto MapToVerificationStatusDto(User user) =>
        new(
            user.Id.Value,
            user.IsIdVerified,
            user.IsDriverLicenseVerified,
            user.IsVerified,
            user.IdentityDocuments.Select(MapToDocumentDto).ToList());

    private AdminUserDto MapToAdminUserDto(User user) =>
        new(
            user.Id.Value,
            user.Email,
            user.Phone ?? string.Empty,
            user.CustomerProfile?.FullName ?? string.Empty,
            user.CustomerProfile?.Address ?? string.Empty,
            user.Role.ToString(),
            user.Status.ToString(),
            user.IsIdVerified,
            user.IsDriverLicenseVerified,
            user.IsVerified,
            user.IdentityDocuments.Select(MapToDocumentDto).ToList());

    public async Task<Result> VerifyEmailAsync(VerifyEmailDto dto, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(dto.Token))
            return Result.Failure(UsersErrors.ActionTokenRequired);

        var now = _clock.GetUtcNow();
        var hash = _tokenService.HashActionToken(dto.Token.Trim());
        var tokenEntity = await _dbContext.UserActionTokens
            .FirstOrDefaultAsync(t => t.TokenHash == hash && t.Type == UserActionTokenType.EmailVerification, ct);

        if (tokenEntity is null || !tokenEntity.IsActiveAt(now))
            return Result.Failure(UsersErrors.ActionTokenInvalidOrExpired);

        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == tokenEntity.UserId, ct);
        if (user is null)
            return Result.Failure(UsersErrors.NotFound);

        var verifyResult = user.MarkEmailVerified(now);
        if (verifyResult.IsFailure)
            return verifyResult;

        tokenEntity.MarkUsed(now);
        await _dbContext.SaveChangesAsync(ct);

        if (_cacheService is not null)
            await _cacheService.RemoveAsync(UserAuthCacheKeys.AuthSnapshot(user.Id.Value), ct);

        return Result.Success();
    }

    public async Task<Result> ResendVerificationEmailAsync(ResendVerificationEmailDto dto, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(dto.Email))
            return Result.Failure(UsersErrors.InvalidEmail);

        var normalizedEmail = dto.Email.Trim().ToLowerInvariant();
        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Email == normalizedEmail, ct);
        if (user is null || user.Status == UserStatus.Banned || user.EmailVerified)
            return Result.Success();

        var now = _clock.GetUtcNow();
        await InvalidateActiveActionTokensAsync(user.Id, UserActionTokenType.EmailVerification, now, ct);

        var (rawToken, tokenEntity) = CreateActionTokenEntity(user.Id, UserActionTokenType.EmailVerification, EmailVerificationTtl);
        await _dbContext.UserActionTokens.AddAsync(tokenEntity, ct);

        if (_eventOutbox is not null)
        {
            await _eventOutbox.SaveChangesAndPublishAsync(
                _dbContext,
                new EmailVerificationRequestedIntegrationEvent(
                    Guid.CreateVersion7(),
                    now,
                    user.Id.Value,
                    user.Email,
                    user.CustomerProfile?.FullName ?? string.Empty,
                    rawToken,
                    tokenEntity.ExpiresAt),
                ct);
        }
        else
        {
            await _dbContext.SaveChangesAsync(ct);
        }

        return Result.Success();
    }

    public async Task<Result> ForgotPasswordAsync(ForgotPasswordDto dto, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(dto.Email))
            return Result.Failure(UsersErrors.InvalidEmail);

        var normalizedEmail = dto.Email.Trim().ToLowerInvariant();
        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Email == normalizedEmail, ct);
        if (user is null || user.Status == UserStatus.Banned)
            return Result.Success();

        var now = _clock.GetUtcNow();
        await InvalidateActiveActionTokensAsync(user.Id, UserActionTokenType.PasswordReset, now, ct);

        var (rawToken, tokenEntity) = CreateActionTokenEntity(user.Id, UserActionTokenType.PasswordReset, PasswordResetTtl);
        await _dbContext.UserActionTokens.AddAsync(tokenEntity, ct);

        if (_eventOutbox is not null)
        {
            await _eventOutbox.SaveChangesAndPublishAsync(
                _dbContext,
                new PasswordResetRequestedIntegrationEvent(
                    Guid.CreateVersion7(),
                    now,
                    user.Id.Value,
                    user.Email,
                    user.CustomerProfile?.FullName ?? string.Empty,
                    rawToken,
                    tokenEntity.ExpiresAt),
                ct);
        }
        else
        {
            await _dbContext.SaveChangesAsync(ct);
        }

        return Result.Success();
    }

    public async Task<Result> ResetPasswordAsync(ResetPasswordDto dto, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(dto.Token))
            return Result.Failure(UsersErrors.ActionTokenRequired);
        var passwordValidation = User.ValidatePasswordStrength(dto.NewPassword);
        if (passwordValidation.IsFailure)
            return passwordValidation;

        var now = _clock.GetUtcNow();
        var hash = _tokenService.HashActionToken(dto.Token.Trim());
        var tokenEntity = await _dbContext.UserActionTokens
            .FirstOrDefaultAsync(t => t.TokenHash == hash && t.Type == UserActionTokenType.PasswordReset, ct);

        if (tokenEntity is null || !tokenEntity.IsActiveAt(now))
            return Result.Failure(UsersErrors.ActionTokenInvalidOrExpired);

        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == tokenEntity.UserId, ct);
        if (user is null)
            return Result.Failure(UsersErrors.NotFound);

        var newPasswordHash = _passwordHasher.HashPassword(new object(), dto.NewPassword);
        var setResult = user.SetPassword(newPasswordHash);
        if (setResult.IsFailure)
            return setResult;

        tokenEntity.MarkUsed(now);

        var activeRefreshTokens = await _dbContext.RefreshTokens
            .Where(t => t.UserId == user.Id && t.RevokedAt == null && t.ExpiresAt > now)
            .ToListAsync(ct);
        foreach (var rt in activeRefreshTokens)
        {
            var revokeResult = rt.Revoke(null, now);
            if (revokeResult.IsFailure)
                return revokeResult;
        }

        await _dbContext.SaveChangesAsync(ct);

        if (_tokenRevocationStore is not null)
            await _tokenRevocationStore.SetTokensValidAfterAsync(
                user.Id.Value,
                now,
                TimeSpan.FromMinutes(_jwtOptions.AccessTokenMinutes) + TimeSpan.FromSeconds(30),
                ct);

        return Result.Success();
    }

    public async Task<Result<AuthResultDto>> LoginWithOAuthAsync(string provider, OAuthLoginDto dto, CancellationToken ct = default)
    {
        if (_oauthValidator is null)
            return Result.Failure<AuthResultDto>(UsersErrors.UnsupportedOAuthProvider);

        var validationResult = await _oauthValidator.ValidateAsync(provider, dto, ct);
        if (validationResult.IsFailure)
            return Result.Failure<AuthResultDto>(validationResult.Error);

        var identity = validationResult.Value;
        var now = _clock.GetUtcNow();

        var existingLogin = await _dbContext.ExternalLogins
            .FirstOrDefaultAsync(el => el.Provider == identity.Provider && el.ProviderUserId == identity.ProviderUserId, ct);

        User? user;
        if (existingLogin is not null)
        {
            user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == existingLogin.UserId, ct);
            if (user is null)
                return Result.Failure<AuthResultDto>(UsersErrors.NotFound);
            var authenticationResult = user.EnsureCanAuthenticate();
            if (authenticationResult.IsFailure)
                return Result.Failure<AuthResultDto>(authenticationResult.Error);
        }
        else
        {
            user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Email == identity.Email, ct);
            if (user is not null)
            {
                var authenticationResult = user.EnsureCanAuthenticate();
                if (authenticationResult.IsFailure)
                    return Result.Failure<AuthResultDto>(authenticationResult.Error);

                if (!identity.EmailVerified)
                    return Result.Failure<AuthResultDto>(UsersErrors.OAuthEmailNotVerified);

                if (!user.EmailVerified)
                    return Result.Failure<AuthResultDto>(UsersErrors.OAuthAccountLinkConflict);

                var linkResult = user.LinkExternalLogin(identity.Provider, identity.ProviderUserId, identity.Email, now);
                if (linkResult.IsFailure)
                    return Result.Failure<AuthResultDto>(linkResult.Error);

                await _dbContext.ExternalLogins.AddAsync(linkResult.Value, ct);
                var verifyResult = user.MarkEmailVerified(now);
                if (verifyResult.IsFailure)
                    return Result.Failure<AuthResultDto>(verifyResult.Error);
            }
            else
            {
                var createResult = User.RegisterExternal(identity.Email, identity.FullName, identity.EmailVerified, now);
                if (createResult.IsFailure)
                    return Result.Failure<AuthResultDto>(createResult.Error);

                user = createResult.Value;
                var linkResult = user.LinkExternalLogin(identity.Provider, identity.ProviderUserId, identity.Email, now);
                if (linkResult.IsFailure)
                    return Result.Failure<AuthResultDto>(linkResult.Error);

                await _dbContext.Users.AddAsync(user, ct);
                await _dbContext.ExternalLogins.AddAsync(linkResult.Value, ct);
            }

            await _dbContext.SaveChangesAsync(ct);

            if (_cacheService is not null)
                await _cacheService.RemoveAsync(UserAuthCacheKeys.AuthSnapshot(user.Id.Value), ct);
        }

        return await IssueTokensAsync(user, null, ct);
    }

    public async Task<Result> LinkOAuthProviderAsync(Guid userId, string provider, OAuthLoginDto dto, CancellationToken ct = default)
    {
        if (_oauthValidator is null)
            return Result.Failure(UsersErrors.UnsupportedOAuthProvider);

        var validationResult = await _oauthValidator.ValidateAsync(provider, dto, ct);
        if (validationResult.IsFailure)
            return Result.Failure(validationResult.Error);

        var identity = validationResult.Value;
        if (!identity.EmailVerified)
            return Result.Failure(UsersErrors.OAuthEmailNotVerified);

        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == UserId.From(userId), ct);
        if (user is null)
            return Result.Failure(UsersErrors.NotFound);

        var authenticationResult = user.EnsureCanAuthenticate();
        if (authenticationResult.IsFailure)
            return authenticationResult;

        var ownerExists = await _dbContext.ExternalLogins
            .AnyAsync(el => el.Provider == identity.Provider && el.ProviderUserId == identity.ProviderUserId, ct);
        if (ownerExists)
            return Result.Failure(UsersErrors.ExternalLoginAlreadyLinked);

        var now = _clock.GetUtcNow();
        var linkResult = user.LinkExternalLogin(identity.Provider, identity.ProviderUserId, identity.Email, now);
        if (linkResult.IsFailure)
            return Result.Failure(linkResult.Error);

        await _dbContext.ExternalLogins.AddAsync(linkResult.Value, ct);
        await _dbContext.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> UnlinkOAuthProviderAsync(Guid userId, string provider, CancellationToken ct = default)
    {
        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == UserId.From(userId), ct);
        if (user is null)
            return Result.Failure(UsersErrors.NotFound);

        var result = user.UnlinkExternalLogin(provider);
        if (result.IsFailure)
            return result;

        await _dbContext.SaveChangesAsync(ct);
        return Result.Success();
    }

    private (string RawToken, UserActionToken Entity) CreateActionTokenEntity(
        UserId userId,
        UserActionTokenType type,
        TimeSpan ttl)
    {
        var now = _clock.GetUtcNow();
        var (rawToken, tokenHash, expiresAt) = _tokenService.CreateActionToken(ttl);
        var entity = new UserActionToken(
            Guid.CreateVersion7(),
            userId,
            type,
            tokenHash,
            expiresAt,
            now);
        return (rawToken, entity);
    }

    private async Task InvalidateActiveActionTokensAsync(
        UserId userId,
        UserActionTokenType type,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var activeTokens = await _dbContext.UserActionTokens
            .Where(t => t.UserId == userId && t.Type == type && t.UsedAt == null && t.ExpiresAt > now)
            .ToListAsync(ct);

        foreach (var token in activeTokens)
        {
            token.MarkUsed(now);
        }
    }

}
