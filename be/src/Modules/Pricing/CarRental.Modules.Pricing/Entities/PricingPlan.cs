using CarRental.Modules.Pricing.Errors;
using System.Text.Json;
using CarRental.BuildingBlocks.Domain;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Pricing.Contracts.Dtos;
using CarRental.Modules.Pricing.Contracts.Enums;
using CarRental.Modules.Pricing.Contracts.Events;

namespace CarRental.Modules.Pricing.Entities;

internal class PricingPlan : AggregateRoot<Guid>
{
    public const int MaxQuoteDurationDays = 365;
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    private readonly List<FeeRule> _feeRules = new();

    public Guid VehicleId { get; private set; }
    public Money? HourlyRate { get; private set; }
    public Money WeekdayRate { get; private set; } = Money.Zero();
    public Money WeekendRate { get; private set; } = Money.Zero();
    public Money DepositAmount { get; private set; } = Money.Zero();
    public int KmLimit { get; private set; }

    public IReadOnlyCollection<FeeRule> FeeRules => _feeRules.AsReadOnly();

    private PricingPlan() { }

    private PricingPlan(
        Guid id,
        Guid vehicleId,
        Money? hourlyRate,
        Money weekdayRate,
        Money weekendRate,
        Money depositAmount,
        int kmLimit)
    {
        Id = id;
        VehicleId = vehicleId;
        HourlyRate = hourlyRate;
        WeekdayRate = weekdayRate;
        WeekendRate = weekendRate;
        DepositAmount = depositAmount;
        KmLimit = kmLimit;
    }

    public static Result ValidateVehicleId(Guid vehicleId) =>
        vehicleId == Guid.Empty ? PricingErrors.InvalidVehicle : Result.Success();

    public static Result<PricingPlan> Create(
        Guid vehicleId,
        Money weekdayRate,
        Money weekendRate,
        Money depositAmount,
        int kmLimit,
        DateTimeOffset now,
        Money? hourlyRate = null)
    {
        var vehicleValidation = ValidateVehicleId(vehicleId);
        if (vehicleValidation.IsFailure)
            return vehicleValidation.Error;

        var validation = ValidateRatesAndLimits(weekdayRate, weekendRate, depositAmount, kmLimit, hourlyRate);
        if (validation.IsFailure)
            return validation.Error;

        var plan = new PricingPlan(Guid.CreateVersion7(), vehicleId, hourlyRate, weekdayRate, weekendRate, depositAmount, kmLimit);
        plan.RaisePricingUpdated(now);

        return plan;
    }

    internal static PricingPlan FromDto(PricingPlanDto dto)
    {
        var plan = new PricingPlan(
            Guid.Empty,
            dto.VehicleId,
            dto.HourlyRate,
            dto.WeekdayRate,
            dto.WeekendRate,
            dto.DepositAmount,
            dto.KmLimit);

        foreach (var rule in dto.FeeRules)
        {
            if (Enum.TryParse<FeeType>(rule.Type, ignoreCase: true, out var feeType))
                plan._feeRules.Add(new FeeRule(Guid.Empty, Guid.Empty, feeType, rule.Amount));
        }

        return plan;
    }

    public Result Update(
        Money weekdayRate,
        Money weekendRate,
        Money depositAmount,
        int kmLimit,
        DateTimeOffset now,
        Money? hourlyRate = null)
    {
        var validation = ValidateRatesAndLimits(weekdayRate, weekendRate, depositAmount, kmLimit, hourlyRate);
        if (validation.IsFailure)
            return validation;

        HourlyRate = hourlyRate;
        WeekdayRate = weekdayRate;
        WeekendRate = weekendRate;
        DepositAmount = depositAmount;
        KmLimit = kmLimit;

        RaisePricingUpdated(now);
        return Result.Success();
    }

    public Result SetFeeRule(FeeType type, Money amount, DateTimeOffset now)
    {
        if (amount is null || amount.Amount < 0)
            return PricingErrors.InvalidFeeAmount;

        if (!string.Equals(amount.Currency, WeekdayRate.Currency, StringComparison.OrdinalIgnoreCase))
            return PricingErrors.CurrencyMismatch;

        var existing = _feeRules.FirstOrDefault(f => f.Type == type);
        if (existing is null)
        {
            _feeRules.Add(new FeeRule(Guid.CreateVersion7(), Id, type, amount));
        }
        else
        {
            existing.UpdateAmount(amount);
        }

        return Result.Success();
    }

    public Result RemoveFeeRule(FeeType type, DateTimeOffset now)
    {
        _feeRules.RemoveAll(f => f.Type == type);
        return Result.Success();
    }

    public PricingPlanVersion CreateVersionSnapshot(DateTimeOffset now)
    {
        var configObj = new
        {
            VehicleId,
            Currency = WeekdayRate.Currency,
            HourlyRate = HourlyRate?.Amount,
            WeekdayRate = WeekdayRate.Amount,
            WeekendRate = WeekendRate.Amount,
            DepositAmount = DepositAmount.Amount,
            KmLimit,
            FeeRules = _feeRules.Select(f => new { Type = f.Type.ToString(), Amount = f.Amount.Amount, Currency = f.Amount.Currency })
        };
        var json = JsonSerializer.Serialize(configObj);
        return new PricingPlanVersion(Guid.CreateVersion7(), VehicleId, json, now, WeekdayRate.Currency);
    }

    public Result<Quote> CalculateQuote(DateTimeRange period)
    {
        if (period is null)
            return PricingErrors.InvalidPeriod;

        if (period.Duration > TimeSpan.FromDays(MaxQuoteDurationDays))
            return PricingErrors.PeriodTooLong;

        try
        {
            var dailyBase = CalculateDailyBase(period);
            var (baseDescription, baseAmount, currency) = dailyBase;

            if (HourlyRate is not null && period.Duration < TimeSpan.FromHours(24))
            {
                var hourlyBase = CalculateHourlyBase(period);
                if (hourlyBase.Amount < dailyBase.Amount)
                {
                    (baseDescription, baseAmount, currency) = hourlyBase;
                }
            }

            return BuildQuote(baseDescription, baseAmount, currency);
        }
        catch (OverflowException)
        {
            return PricingErrors.AmountOverflow;
        }
    }

    private static Result ValidateRatesAndLimits(
        Money weekdayRate,
        Money weekendRate,
        Money depositAmount,
        int kmLimit,
        Money? hourlyRate)
    {
        if (weekdayRate is null || weekdayRate.Amount <= 0)
            return PricingErrors.InvalidWeekdayRate;

        if (weekendRate is null || weekendRate.Amount <= 0)
            return PricingErrors.InvalidWeekendRate;

        if (hourlyRate is not null && hourlyRate.Amount <= 0)
            return PricingErrors.InvalidHourlyRate;

        if (depositAmount is null || depositAmount.Amount < 0)
            return PricingErrors.InvalidDeposit;

        if (kmLimit <= 0)
            return PricingErrors.InvalidKmLimit;

        var currency = weekdayRate.Currency;
        if (!string.Equals(weekendRate.Currency, currency, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(depositAmount.Currency, currency, StringComparison.OrdinalIgnoreCase)
            || (hourlyRate is not null && !string.Equals(hourlyRate.Currency, currency, StringComparison.OrdinalIgnoreCase)))
        {
            return PricingErrors.CurrencyMismatch;
        }

        return Result.Success();
    }

    private void RaisePricingUpdated(DateTimeOffset now)
    {
        var dailyMin = Math.Min(WeekdayRate.Amount, WeekendRate.Amount);
        var minPrice = HourlyRate is not null
            ? Math.Min(dailyMin, HourlyRate.Amount <= long.MaxValue / 24 ? HourlyRate.Amount * 24 : dailyMin)
            : dailyMin;
        Raise(new PricingUpdated(Guid.CreateVersion7(), now, VehicleId, minPrice));
    }

    private (string Description, long Amount, string Currency) CalculateHourlyBase(DateTimeRange period)
    {
        var totalHours = Math.Max(1, (int)Math.Ceiling(period.Duration.TotalHours));
        var hourlyTotal = checked(HourlyRate!.Amount * totalHours);
        return ($"Rent ({totalHours} hours)", hourlyTotal, HourlyRate.Currency);
    }

    private (string Description, long Amount, string Currency) CalculateDailyBase(DateTimeRange period)
    {
        // Bill in 24-hour blocks matching HandoverContext.GetBillableDays(), classified in UTC+7 (Vietnam Time).
        var billableDays = Math.Max(1, (int)Math.Ceiling(period.Duration.TotalDays));
        var startDateVn = period.Start.ToOffset(VietnamOffset).Date;

        var fullWeeks = billableDays / 7;
        var remainingDays = billableDays % 7;
        var weekdayCount = fullWeeks * 5;
        var weekendCount = fullWeeks * 2;
        var startDow = (int)startDateVn.DayOfWeek;

        for (var i = 0; i < remainingDays; i++)
        {
            var dow = (DayOfWeek)((startDow + i) % 7);
            if (dow is DayOfWeek.Saturday or DayOfWeek.Sunday)
            {
                weekendCount++;
            }
            else
            {
                weekdayCount++;
            }
        }

        var weekdayTotal = checked(weekdayCount * WeekdayRate.Amount);
        var weekendTotal = checked(weekendCount * WeekendRate.Amount);
        var totalRent = checked(weekdayTotal + weekendTotal);

        return ($"Rent ({weekdayCount} weekdays, {weekendCount} weekend days)", totalRent, WeekdayRate.Currency);
    }

    private Quote BuildQuote(string baseDescription, long baseAmount, string currency)
    {
        var lines = new List<QuoteLine>
        {
            new(QuoteLineType.BaseRate, baseDescription, new Money(baseAmount, currency))
        };

        var subtotal = baseAmount;
        var cleaningRule = _feeRules.FirstOrDefault(f => f.Type == FeeType.Cleaning);
        if (cleaningRule is not null && cleaningRule.Amount.Amount > 0)
        {
            lines.Add(new QuoteLine(QuoteLineType.CleaningFee, "Cleaning fee", cleaningRule.Amount));
            subtotal = checked(subtotal + cleaningRule.Amount.Amount);
        }

        lines.Add(new QuoteLine(QuoteLineType.Deposit, "Security deposit", DepositAmount));

        var overKmFee = _feeRules.FirstOrDefault(f => f.Type == FeeType.OverKm)?.Amount;

        return new Quote(
            VehicleId,
            new Money(subtotal, currency),
            DepositAmount,
            KmLimit,
            overKmFee,
            lines,
            CancellationPolicy.Standard);
    }
}
