using CarRental.Modules.Payments.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarRental.Modules.Payments.Data.Configurations;

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("payments");

        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id)
            .HasConversion(id => id.Value, val => new PaymentId(val))
            .ValueGeneratedNever()
            .HasColumnName("id");

        builder.Property(p => p.BookingId)
            .IsRequired()
            .HasColumnName("booking_id");

        builder.HasIndex(p => p.BookingId);

        builder.OwnsOne(p => p.Amount, nav =>
        {
            nav.Property(m => m.Amount)
                .IsRequired()
                .HasColumnName("amount");
            nav.Property(m => m.Currency)
                .IsRequired()
                .HasMaxLength(8)
                .HasColumnName("currency");
        });

        builder.OwnsOne(p => p.DepositPortion, nav =>
        {
            nav.Property(m => m.Amount)
                .IsRequired()
                .HasColumnName("deposit_portion_amount");
            nav.Property(m => m.Currency)
                .IsRequired()
                .HasMaxLength(8)
                .HasColumnName("deposit_portion_currency");
        });

        builder.OwnsOne(p => p.DepositRefundedAmount, nav =>
        {
            nav.Property(m => m.Amount)
                .IsRequired()
                .HasDefaultValue(0L)
                .HasColumnName("deposit_refunded_amount");
            nav.Property(m => m.Currency)
                .IsRequired()
                .HasMaxLength(8)
                .HasDefaultValue("VND")
                .HasColumnName("deposit_refunded_currency");
        });

        builder.OwnsOne(p => p.RefundedAmount, nav =>
        {
            nav.Property(m => m.Amount)
                .IsRequired()
                .HasDefaultValue(0L)
                .HasColumnName("refunded_amount");
            nav.Property(m => m.Currency)
                .IsRequired()
                .HasMaxLength(8)
                .HasDefaultValue("VND")
                .HasColumnName("refunded_currency");
        });

        builder.Property(p => p.Status)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired()
            .HasColumnName("status");

        builder.Property(p => p.GatewayReferenceId)
            .HasMaxLength(128)
            .HasColumnName("gateway_reference_id");

        builder.HasIndex(p => p.GatewayReferenceId);

        builder.Property(p => p.GatewayTransactionId)
            .HasMaxLength(128)
            .HasColumnName("gateway_transaction_id");

        builder.HasIndex(p => p.GatewayTransactionId)
            .IsUnique()
            .HasFilter("gateway_transaction_id IS NOT NULL");

        builder.Property(p => p.GatewayCurrency)
            .HasMaxLength(8)
            .HasColumnName("gateway_currency");

        builder.Property(p => p.GatewayAmount)
            .HasColumnType("numeric(18,2)")
            .HasColumnName("gateway_amount");

        builder.Property(p => p.ExchangeRateSnapshot)
            .HasColumnType("numeric(18,6)")
            .HasColumnName("exchange_rate_snapshot");

        builder.Property(p => p.GatewayPayDate)
            .HasMaxLength(32)
            .HasColumnName("gateway_pay_date");

        builder.Property(p => p.Method)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired()
            .HasColumnName("method");

        builder.Property(p => p.FailureReason)
            .HasMaxLength(500)
            .HasColumnName("failure_reason");

        builder.Property(p => p.RefundTransactionId)
            .HasMaxLength(128)
            .HasColumnName("refund_transaction_id");

        builder.Property(p => p.RefundReason)
            .HasMaxLength(500)
            .HasColumnName("refund_reason");

        builder.Property(p => p.CreatedAt)
            .IsRequired()
            .HasColumnName("created_at");

        builder.Property(p => p.CompletedAt)
            .HasColumnName("completed_at");

        builder.Property(p => p.RefundedAt)
            .HasColumnName("refunded_at");

        builder.Property(p => p.Version)
            .IsRowVersion()
            .HasColumnName("xmin");

        builder.Ignore(p => p.HasDeposit);
        builder.Ignore(p => p.RentPortion);
        builder.Ignore(p => p.RentRefundedAmount);
        builder.Ignore(p => p.RemainingRefundableAmount);
        builder.Ignore(p => p.RemainingRentRefundableAmount);
        builder.Ignore(p => p.RemainingDepositRefundableAmount);
        builder.Ignore(p => p.CanBeRefunded);
    }
}
