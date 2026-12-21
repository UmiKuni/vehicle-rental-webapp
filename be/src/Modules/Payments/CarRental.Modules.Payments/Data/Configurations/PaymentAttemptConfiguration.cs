using CarRental.Modules.Payments.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarRental.Modules.Payments.Data.Configurations;

internal sealed class PaymentAttemptConfiguration : IEntityTypeConfiguration<PaymentAttempt>
{
    public void Configure(EntityTypeBuilder<PaymentAttempt> builder)
    {
        builder.ToTable("payment_attempts");

        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id)
            .ValueGeneratedNever()
            .HasColumnName("id");

        builder.Property(a => a.PaymentId)
            .IsRequired()
            .HasColumnName("payment_id");

        builder.HasIndex(a => a.PaymentId);

        builder.Property(a => a.Method)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired()
            .HasColumnName("method");

        builder.Property(a => a.GatewayReferenceId)
            .HasMaxLength(200)
            .IsRequired()
            .HasColumnName("gateway_reference_id");

        builder.HasIndex(a => a.GatewayReferenceId);

        builder.Property(a => a.GatewayCurrency)
            .HasMaxLength(8)
            .HasColumnName("gateway_currency");

        builder.Property(a => a.GatewayAmount)
            .HasColumnType("numeric(18,4)")
            .HasColumnName("gateway_amount");

        builder.Property(a => a.ExchangeRateSnapshot)
            .HasColumnType("numeric(18,6)")
            .HasColumnName("exchange_rate_snapshot");

        builder.Property(a => a.CreatedAt)
            .IsRequired()
            .HasColumnName("created_at");
    }
}
