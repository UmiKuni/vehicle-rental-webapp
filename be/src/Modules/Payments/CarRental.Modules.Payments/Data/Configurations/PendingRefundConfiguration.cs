using CarRental.Modules.Payments.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarRental.Modules.Payments.Data.Configurations;

internal sealed class PendingRefundConfiguration : IEntityTypeConfiguration<PendingRefund>
{
    public void Configure(EntityTypeBuilder<PendingRefund> builder)
    {
        builder.ToTable("pending_refunds");

        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id)
            .ValueGeneratedNever()
            .HasColumnName("id");

        builder.Property(r => r.PaymentId)
            .IsRequired()
            .HasColumnName("payment_id");

        builder.HasIndex(r => r.PaymentId);

        builder.Property(r => r.BookingId)
            .IsRequired()
            .HasColumnName("booking_id");

        builder.HasIndex(r => r.BookingId);

        builder.Property(r => r.Method)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired()
            .HasColumnName("method");

        builder.OwnsOne(r => r.Amount, nav =>
        {
            nav.Property(m => m.Amount)
                .IsRequired()
                .HasColumnName("amount");
            nav.Property(m => m.Currency)
                .IsRequired()
                .HasMaxLength(8)
                .HasColumnName("currency");
        });

        builder.OwnsOne(r => r.RentRefundedPortion, nav =>
        {
            nav.Property(m => m.Amount)
                .IsRequired()
                .HasColumnName("rent_refunded_portion_amount");
            nav.Property(m => m.Currency)
                .IsRequired()
                .HasMaxLength(8)
                .HasColumnName("rent_refunded_portion_currency");
        });

        builder.Property(r => r.IsDepositRefund)
            .IsRequired()
            .HasColumnName("is_deposit_refund");

        builder.Property(r => r.IdempotencyKey)
            .HasMaxLength(128)
            .IsRequired()
            .HasColumnName("idempotency_key");

        builder.HasIndex(r => r.IdempotencyKey).IsUnique();

        builder.Property(r => r.GatewayRefundTransactionId)
            .HasMaxLength(128)
            .HasColumnName("gateway_refund_transaction_id");

        builder.HasIndex(r => r.GatewayRefundTransactionId);

        builder.Property(r => r.Reason)
            .HasMaxLength(500)
            .IsRequired()
            .HasColumnName("reason");

        builder.Property(r => r.Status)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired()
            .HasColumnName("status");

        builder.HasIndex(r => r.Status);

        builder.Property(r => r.RetryCount)
            .IsRequired()
            .HasColumnName("retry_count");

        builder.Property(r => r.LastError)
            .HasMaxLength(500)
            .HasColumnName("last_error");

        builder.Property(r => r.CreatedAt)
            .IsRequired()
            .HasColumnName("created_at");

        builder.Property(r => r.UpdatedAt)
            .IsRequired()
            .HasColumnName("updated_at");

        builder.Property(r => r.CompletedAt)
            .HasColumnName("completed_at");

        builder.Property(r => r.Version)
            .IsRowVersion()
            .HasColumnName("xmin");
    }
}
