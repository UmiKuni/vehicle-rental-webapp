using CarRental.Modules.Fleet.Contracts.Enums;
using CarRental.Modules.Fleet.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarRental.Modules.Fleet.Data.Configurations;

public class VehicleModelConfiguration : IEntityTypeConfiguration<VehicleModel>
{
    public void Configure(EntityTypeBuilder<VehicleModel> builder)
    {
        builder.ToTable("vehicle_models");

        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id)
            .ValueGeneratedNever()
            .HasColumnName("id");

        builder.Property(m => m.BrandId)
            .IsRequired()
            .HasColumnName("brand_id");

        builder.HasIndex(m => m.BrandId);

        builder.HasOne<VehicleBrand>()
            .WithMany()
            .HasForeignKey(m => m.BrandId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(m => m.Name)
            .IsRequired()
            .HasMaxLength(100)
            .HasColumnName("name");

        builder.Property<string>("normalized_name")
            .IsRequired()
            .HasComputedColumnSql("lower(name)", stored: true);

        builder.HasIndex(nameof(VehicleModel.BrandId), "normalized_name")
            .IsUnique()
            .HasDatabaseName("IX_vehicle_models_brand_id_normalized_name");

        builder.Property(m => m.VehicleType)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired()
            .HasDefaultValue(VehicleType.Car)
            .HasColumnName("vehicle_type");

        builder.HasIndex(m => new { m.BrandId, m.VehicleType });
    }
}
