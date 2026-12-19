using CarRental.Modules.Payments.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarRental.Modules.Payments.Data.Configurations;

internal sealed class LatePaymentRefundConfiguration : IEntityTypeConfiguration<LatePaymentRefund>
{
    public void Configure(EntityTypeBuilder<LatePaymentRefund> builder)
    {
        builder.ToTable("late_payment_refunds");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id)
            .ValueGeneratedNever()
            .HasColumnName("id");

        builder.Property(x => x.BookingId)
            .IsRequired()
            .HasColumnName("booking_id");

        builder.HasIndex(x => x.BookingId);

        builder.Property(x => x.PaymentId)
            .IsRequired()
            .HasColumnName("payment_id");

        builder.HasIndex(x => x.PaymentId);

        builder.Property(x => x.CustomerId)
            .IsRequired()
            .HasColumnName("customer_id");

        builder.Property(x => x.Method)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired()
            .HasColumnName("method");

        builder.Property(x => x.GatewayTransactionId)
            .HasMaxLength(128)
            .IsRequired()
            .HasColumnName("gateway_transaction_id");

        builder.HasIndex(x => x.GatewayTransactionId)
            .IsUnique();

        builder.Property(x => x.GatewayPayDate)
            .HasMaxLength(32)
            .HasColumnName("gateway_pay_date");

        builder.Property(x => x.GatewayCurrency)
            .HasMaxLength(8)
            .HasColumnName("gateway_currency");

        builder.Property(x => x.GatewayAmount)
            .HasColumnType("numeric(18,2)")
            .HasColumnName("gateway_amount");

        builder.Property(x => x.ExchangeRateSnapshot)
            .HasColumnType("numeric(18,6)")
            .HasColumnName("exchange_rate_snapshot");

        builder.OwnsOne(x => x.Amount, nav =>
        {
            nav.Property(m => m.Amount)
                .IsRequired()
                .HasColumnName("amount");
            nav.Property(m => m.Currency)
                .IsRequired()
                .HasMaxLength(8)
                .HasColumnName("currency");
        });

        builder.Property(x => x.OriginalPaymentCompletedAt)
            .IsRequired()
            .HasColumnName("original_payment_completed_at");

        builder.Property(x => x.RecordedAt)
            .IsRequired()
            .HasColumnName("recorded_at");

        builder.Property(x => x.Reason)
            .HasMaxLength(LatePaymentRefund.MaxReasonLength)
            .IsRequired()
            .HasColumnName("reason");

        builder.Property(x => x.Status)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired()
            .HasColumnName("status");

        builder.HasIndex(x => x.Status);

        builder.Property(x => x.AttemptCount)
            .IsRequired()
            .HasDefaultValue(0)
            .HasColumnName("attempt_count");

        builder.Property(x => x.LastAttemptAt)
            .HasColumnName("last_attempt_at");

        builder.Property(x => x.LastError)
            .HasMaxLength(LatePaymentRefund.MaxErrorLength)
            .HasColumnName("last_error");

        builder.Property(x => x.RefundTransactionId)
            .HasMaxLength(128)
            .HasColumnName("refund_transaction_id");

        builder.Property(x => x.RefundedAt)
            .HasColumnName("refunded_at");

        builder.Property(x => x.Version)
            .IsRowVersion()
            .HasColumnName("xmin");
    }
}
