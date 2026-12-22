using System.Text.Json;
using CarRental.BuildingBlocks.Domain;
using CarRental.BuildingBlocks.Domain.ValueObjects;

namespace CarRental.Modules.Bookings.Entities;

internal sealed record CancellationRefundTierInput(int HoursBeforeStart, decimal RefundPercent);

internal class CancellationPolicySnapshot : Entity<BookingId>
{
    public BookingId BookingId { get; private set; }
    public string PolicyDetailsJson { get; private set; } = string.Empty;

    private CancellationPolicySnapshot() { }

    private CancellationPolicySnapshot(BookingId bookingId, string policyDetailsJson)
    {
        Id = bookingId;
        BookingId = bookingId;
        PolicyDetailsJson = string.IsNullOrWhiteSpace(policyDetailsJson) ? "[]" : policyDetailsJson;
    }

    internal static CancellationPolicySnapshot CreateFromRefundTiers(
        BookingId bookingId,
        IEnumerable<CancellationRefundTierInput>? tiers)
    {
        var policyTiers = tiers?
            .Select(t => new PolicyTier(t.HoursBeforeStart, Math.Clamp(100m - t.RefundPercent, 0m, 100m)))
            .ToList();

        var policyJson = policyTiers is { Count: > 0 }
            ? JsonSerializer.Serialize(policyTiers)
            : "[]";

        return new CancellationPolicySnapshot(bookingId, policyJson);
    }

    public (Money PenaltyAmount, Money RefundableAmount) Calculate(Money rentAmount, Money depositAmount, TimeSpan timeUntilStart)
    {
        decimal penaltyPercent = 100m;

        try
        {
            if (!string.IsNullOrWhiteSpace(PolicyDetailsJson) && PolicyDetailsJson != "[]")
            {
                var tiers = JsonSerializer.Deserialize<List<PolicyTier>>(PolicyDetailsJson, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                if (tiers is { Count: > 0 })
                {
                    // Sort descending by hours threshold
                    var matchedTier = tiers
                        .OrderByDescending(t => t.HoursBeforeStart)
                        .FirstOrDefault(t => timeUntilStart.TotalHours >= t.HoursBeforeStart);

                    if (matchedTier != null)
                    {
                        penaltyPercent = matchedTier.PenaltyPercent;
                    }
                }
            }
            else
            {
                // Default fallback aligned with Pricing CancellationPolicy.Standard:
                // >= 48h: 0% penalty, >= 24h: 50% penalty, < 24h: 100% penalty
                if (timeUntilStart.TotalHours >= 48)
                {
                    penaltyPercent = 0m;
                }
                else if (timeUntilStart.TotalHours >= 24)
                {
                    penaltyPercent = 50m;
                }
                else
                {
                    penaltyPercent = 100m;
                }
            }
        }
        catch
        {
            penaltyPercent = timeUntilStart.TotalHours >= 48 ? 0m : timeUntilStart.TotalHours >= 24 ? 50m : 100m;
        }

        penaltyPercent = Math.Clamp(penaltyPercent, 0m, 100m);
        var penalty = rentAmount.Percent(penaltyPercent);
        var refundableRent = rentAmount.Subtract(penalty);
        var totalRefundable = refundableRent.Add(depositAmount);

        return (penalty, totalRefundable);
    }

    private sealed record PolicyTier(int HoursBeforeStart, decimal PenaltyPercent);
}
