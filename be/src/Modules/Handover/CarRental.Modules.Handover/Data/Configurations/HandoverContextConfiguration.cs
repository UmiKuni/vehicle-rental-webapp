using CarRental.Modules.Handover.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarRental.Modules.Handover.Data.Configurations;

internal sealed class HandoverContextConfiguration : IEntityTypeConfiguration<HandoverContext>
{
    public void Configure(EntityTypeBuilder<HandoverContext> builder)
    {
        builder.ToTable("handover_contexts");

        builder.HasKey(c => c.BookingId);
        builder.Property(c => c.BookingId)
            .ValueGeneratedNever()
            .HasColumnName("booking_id");

        builder.Ignore(c => c.Id);

        builder.Property(c => c.VehicleId)
            .IsRequired()
            .HasColumnName("vehicle_id");

        builder.Property(c => c.CustomerId)
            .IsRequired()
            .HasColumnName("customer_id");

        builder.Property(c => c.OwnerId)
            .IsRequired()
            .HasColumnName("owner_id");

        builder.Property(c => c.StartTime)
            .IsRequired()
            .HasColumnName("start_time");

        builder.Property(c => c.EndTime)
            .IsRequired()
            .HasColumnName("end_time");

        builder.Property(c => c.KmLimitPerDay)
            .HasColumnName("km_limit_per_day");

        builder.Property(c => c.OverKmFeePerKm)
            .HasColumnType("numeric(18,2)")
            .HasColumnName("over_km_fee_per_km");

        builder.Property(c => c.IsActive)
            .IsRequired()
            .HasColumnName("is_active");
    }
}
