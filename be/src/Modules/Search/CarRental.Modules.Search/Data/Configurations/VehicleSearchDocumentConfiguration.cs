using CarRental.Modules.Search.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarRental.Modules.Search.Data.Configurations;

public sealed class VehicleSearchDocumentConfiguration : IEntityTypeConfiguration<VehicleSearchDocument>
{
    public void Configure(EntityTypeBuilder<VehicleSearchDocument> builder)
    {
        builder.ToTable("vehicle_search_documents");

        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id)
            .ValueGeneratedNever()
            .HasColumnName("vehicle_id");

        builder.OwnsOne(d => d.Location, loc =>
        {
            loc.Property(p => p.Latitude)
                .HasColumnName("location_lat");
            loc.Property(p => p.Longitude)
                .HasColumnName("location_lon");
        });
        builder.Navigation(d => d.Location).IsRequired(false);

        builder.Property(d => d.GeoLocation)
            .HasColumnType("geography(Point, 4326)")
            .HasColumnName("geo_location");

        builder.HasIndex(d => d.GeoLocation)
            .HasMethod("GIST");

        builder.Property(d => d.Brand)
            .IsRequired()
            .HasMaxLength(100)
            .HasColumnName("brand");

        builder.Property(d => d.Model)
            .IsRequired()
            .HasMaxLength(100)
            .HasColumnName("model");

        builder.Property(d => d.Seats)
            .IsRequired()
            .HasColumnName("seats");

        builder.Property(d => d.Transmission)
            .IsRequired()
            .HasMaxLength(32)
            .HasColumnName("transmission");

        builder.Property(d => d.VehicleType)
            .IsRequired()
            .HasMaxLength(32)
            .HasDefaultValue("Car")
            .HasColumnName("vehicle_type");

        builder.HasIndex(d => d.VehicleType);

        builder.Property(d => d.Address)
            .IsRequired()
            .HasMaxLength(500)
            .HasColumnName("address");

        builder.Property(d => d.PrimaryImageKey)
            .HasMaxLength(512)
            .HasColumnName("primary_image_key");

        builder.HasIndex(d => new { d.VehicleType, d.Transmission, d.Seats, d.PriceFrom, d.AverageRating })
            .HasFilter("is_published = true AND price_from IS NOT NULL");

        builder.HasIndex(d => d.Brand)
            .HasMethod("GIN")
            .HasOperators("gin_trgm_ops");

        builder.HasIndex(d => d.Model)
            .HasMethod("GIN")
            .HasOperators("gin_trgm_ops");

        builder.Property(d => d.PriceFrom)
            .HasPrecision(18, 2)
            .HasColumnName("price_from");

        builder.Property(d => d.AverageRating)
            .HasPrecision(3, 2)
            .HasColumnName("average_rating");

        builder.Property(d => d.TotalReviews)
            .IsRequired()
            .HasColumnName("total_reviews");

        builder.Property(d => d.IsPublished)
            .IsRequired()
            .HasColumnName("is_published");

        builder.Property(d => d.LastFleetEventAt)
            .HasColumnName("last_fleet_event_at");

        builder.Property(d => d.LastPricingEventAt)
            .HasColumnName("last_pricing_event_at");

        builder.Property(d => d.LastRatingEventAt)
            .HasColumnName("last_rating_event_at");

        builder.Property(d => d.Version)
            .IsRowVersion()
            .HasColumnName("xmin");
    }
}
