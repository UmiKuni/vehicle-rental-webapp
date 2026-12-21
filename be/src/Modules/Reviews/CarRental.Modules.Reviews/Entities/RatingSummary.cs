using CarRental.BuildingBlocks.Domain;

namespace CarRental.Modules.Reviews.Entities;

public class RatingSummary : AggregateRoot<Guid>
{
    public Guid VehicleId => Id;
    public decimal AverageRating { get; private set; }
    public int TotalReviews { get; private set; }
    public int RatingSum { get; private set; }

    private RatingSummary() { }

    private RatingSummary(Guid vehicleId)
    {
        Id = vehicleId;
        AverageRating = 0m;
        TotalReviews = 0;
        RatingSum = 0;
    }

    public static RatingSummary Create(Guid vehicleId)
    {
        return new RatingSummary(vehicleId);
    }

    public void AddRating(int rating)
    {
        var clamped = Math.Clamp(rating, 1, 5);
        RatingSum += clamped;
        TotalReviews += 1;
        AverageRating = Math.Clamp(
            Math.Round((decimal)RatingSum / TotalReviews, 2, MidpointRounding.AwayFromZero),
            0m,
            5m);
    }

    public void RemoveRating(int rating)
    {
        if (TotalReviews <= 1)
        {
            TotalReviews = 0;
            RatingSum = 0;
            AverageRating = 0m;
            return;
        }

        var clamped = Math.Clamp(rating, 1, 5);
        RatingSum = Math.Max(0, RatingSum - clamped);
        TotalReviews -= 1;
        AverageRating = Math.Clamp(
            Math.Round((decimal)RatingSum / TotalReviews, 2, MidpointRounding.AwayFromZero),
            0m,
            5m);
    }
}
