using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Messaging;
using CarRental.BuildingBlocks.Redis;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Fleet.Contracts;
using CarRental.Modules.Pricing.Contracts;
using CarRental.Modules.Pricing.Contracts.Dtos;
using CarRental.Modules.Pricing.Contracts.Enums;
using CarRental.Modules.Pricing.Data;
using CarRental.Modules.Pricing.Entities;
using CarRental.Modules.Pricing.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace CarRental.Modules.Pricing.Services;

internal sealed class PricingApiService : IPricingApi
{
    private static readonly TimeSpan PlanCacheTtl = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan VehicleLockTtl = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan VehicleLockWait = TimeSpan.FromSeconds(3);

    private readonly PricingDbContext _dbContext;
    private readonly IFleetApi _fleetApi;
    private readonly IEventOutbox _eventOutbox;
    private readonly TimeProvider _clock;
    private readonly ICacheService? _cacheService;
    private readonly IDistributedLockProvider? _lockProvider;
    private readonly ILogger<PricingApiService> _logger;

    public PricingApiService(
        PricingDbContext dbContext,
        IFleetApi fleetApi,
        IEventOutbox eventOutbox,
        TimeProvider clock,
        ICacheService? cacheService = null,
        IDistributedLockProvider? lockProvider = null,
        ILogger<PricingApiService>? logger = null)
    {
        _dbContext = dbContext;
        _fleetApi = fleetApi;
        _eventOutbox = eventOutbox;
        _clock = clock;
        _cacheService = cacheService;
        _lockProvider = lockProvider;
        _logger = logger ?? NullLogger<PricingApiService>.Instance;
    }

    public async Task<Result<PricingPlanDto>> GetPricingAsync(
        Guid vehicleId,
        CancellationToken ct = default)
    {
        if (vehicleId == Guid.Empty)
            return PricingErrors.NotFound;

        var cacheKey = PricingPlanCacheKey(vehicleId);
        if (_cacheService is not null)
        {
            var cached = await _cacheService.GetAsync<PricingPlanDto>(cacheKey, ct);
            if (cached is not null)
                return cached;
        }

        var planResult = await GetPlanOrFailAsync(vehicleId, ct);
        if (planResult.IsFailure)
            return planResult.Error;

        var dto = ToDto(planResult.Value);
        if (_cacheService is not null)
            await _cacheService.SetAsync(cacheKey, dto, PlanCacheTtl, ct);

        return dto;
    }

    public async Task<Result<QuoteDto>> GetQuoteAsync(
        Guid vehicleId,
        DateTimeRange period,
        CancellationToken ct = default)
    {
        var planDtoResult = await GetPricingAsync(vehicleId, ct);
        if (planDtoResult.IsFailure)
            return planDtoResult.Error;

        var quoteResult = PricingPlan.FromDto(planDtoResult.Value).CalculateQuote(period);
        if (quoteResult.IsFailure)
            return quoteResult.Error;

        return quoteResult.Value.ToDto();
    }

    public async Task<Result<PricingPlanDto>> ConfigurePricingAsync(
        Guid vehicleId,
        ConfigurePricingDto dto,
        CancellationToken ct = default)
    {
        var vehicleValidation = PricingPlan.ValidateVehicleId(vehicleId);
        if (vehicleValidation.IsFailure)
            return vehicleValidation.Error;

        var authResult = await EnsureVehicleOwnerAsync(vehicleId, dto.OwnerId, ct);
        if (authResult.IsFailure)
            return authResult.Error;

        var now = _clock.GetUtcNow();
        IDistributedLockHandle? vehicleLock = null;
        if (_lockProvider is not null)
        {
            vehicleLock = await _lockProvider.TryAcquireAsync(
                $"lock:pricing:vehicle:{vehicleId:N}",
                VehicleLockTtl,
                VehicleLockWait,
                ct);
            if (vehicleLock is null)
                return PricingErrors.ConcurrentModification;
        }

        PricingPlan plan;
        try
        {
            await using var transaction = await _dbContext.Database.BeginTransactionAsync(ct);

            var planResult = await UpsertPlanAsync(vehicleId, dto, now, ct);
            if (planResult.IsFailure)
                return planResult.Error;

            plan = planResult.Value;
            _dbContext.FeeRules.AddRange(plan.FeeRules);
            _dbContext.PricingPlanVersions.Add(plan.CreateVersionSnapshot(now));

            var integrationEvents = plan.DomainEvents.OfType<IIntegrationEvent>().ToList();
            plan.ClearDomainEvents();

            await _eventOutbox.SaveChangesAndPublishRangeAsync(_dbContext, integrationEvents, ct);
            if (_dbContext.Database.CurrentTransaction is not null)
                await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            _logger.LogWarning(ex, "Unique violation while updating pricing plan for Vehicle {VehicleId}.", vehicleId);
            return PricingErrors.ConcurrentModification;
        }
        catch (DbUpdateConcurrencyException ex)
        {
            _logger.LogWarning(ex, "Concurrency conflict while updating pricing plan for Vehicle {VehicleId}.", vehicleId);
            return PricingErrors.ConcurrentModification;
        }
        finally
        {
            if (vehicleLock is not null)
                await vehicleLock.DisposeAsync();
        }

        if (_cacheService is not null)
        {
            try
            {
                await _cacheService.RemoveAsync(PricingPlanCacheKey(vehicleId), ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Failed to invalidate pricing cache for Vehicle {VehicleId}.", vehicleId);
            }
        }

        return ToDto(plan);
    }

    private static string PricingPlanCacheKey(Guid vehicleId) => $"pricing:plan:{vehicleId:D}";

    private async Task<Result<PricingPlan>> GetPlanOrFailAsync(Guid vehicleId, CancellationToken ct)
    {
        var plan = await _dbContext.PricingPlans
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.VehicleId == vehicleId, ct);

        return plan is not null ? plan : PricingErrors.NotFound;
    }

    private async Task<Result> EnsureVehicleOwnerAsync(Guid vehicleId, Guid ownerId, CancellationToken ct)
    {
        var vehicleResult = await _fleetApi.GetVehicleSummaryAsync(vehicleId, ct);
        if (vehicleResult.IsFailure)
            return vehicleResult.Error;

        return vehicleResult.Value.OwnerId == ownerId
            ? Result.Success()
            : PricingErrors.OwnerRequired;
    }

    private async Task<Result<PricingPlan>> UpsertPlanAsync(
        Guid vehicleId,
        ConfigurePricingDto dto,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var plan = await _dbContext.PricingPlans
            .IgnoreAutoIncludes()
            .SingleOrDefaultAsync(p => p.VehicleId == vehicleId, ct);

        if (plan is null)
        {
            var createResult = PricingPlan.Create(
                vehicleId,
                dto.WeekdayRate,
                dto.WeekendRate,
                dto.DepositAmount,
                dto.KmLimit,
                now,
                dto.HourlyRate);
            if (createResult.IsFailure)
                return createResult.Error;

            plan = createResult.Value;
            _dbContext.PricingPlans.Add(plan);
        }
        else
        {
            // Validate plan rates and fee rules BEFORE deleting existing FeeRules.
            var updateResult = plan.Update(
                dto.WeekdayRate,
                dto.WeekendRate,
                dto.DepositAmount,
                dto.KmLimit,
                now,
                dto.HourlyRate);
            if (updateResult.IsFailure)
                return updateResult.Error;

            var feeValidationResult = ApplyFeeRules(plan, dto, now);
            if (feeValidationResult.IsFailure)
                return feeValidationResult.Error;

            await _dbContext.FeeRules
                .Where(rule => rule.PricingPlanId == plan.Id)
                .ExecuteDeleteAsync(ct);

            return plan;
        }

        var feeResult = ApplyFeeRules(plan, dto, now);
        if (feeResult.IsFailure)
            return feeResult.Error;

        return plan;
    }

    private static Result ApplyFeeRules(PricingPlan plan, ConfigurePricingDto dto, DateTimeOffset now)
    {
        var overKmResult = ApplyFeeRule(plan, FeeType.OverKm, dto.OverKmFee, now);
        if (overKmResult.IsFailure)
            return overKmResult;

        return ApplyFeeRule(plan, FeeType.Cleaning, dto.CleaningFee, now);
    }

    private static Result ApplyFeeRule(
        PricingPlan plan,
        FeeType type,
        Money? amount,
        DateTimeOffset now) =>
        amount is null
            ? plan.RemoveFeeRule(type, now)
            : plan.SetFeeRule(type, amount, now);

    private static PricingPlanDto ToDto(PricingPlan plan) =>
        new(
            plan.VehicleId,
            plan.HourlyRate,
            plan.WeekdayRate,
            plan.WeekendRate,
            plan.DepositAmount,
            plan.KmLimit,
            plan.FeeRules
                .OrderBy(f => f.Type)
                .Select(f => new FeeRuleDto(f.Type.ToString(), f.Amount))
                .ToList());

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
