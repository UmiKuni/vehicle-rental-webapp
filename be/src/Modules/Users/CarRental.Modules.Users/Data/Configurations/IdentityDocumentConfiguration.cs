using CarRental.Modules.Users.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarRental.Modules.Users.Data.Configurations;

public class IdentityDocumentConfiguration : IEntityTypeConfiguration<IdentityDocument>
{
    public void Configure(EntityTypeBuilder<IdentityDocument> builder)
    {
        builder.ToTable("identity_documents");

        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id)
            .ValueGeneratedNever()
            .HasColumnName("id");

        builder.Property(d => d.UserId)
            .HasConversion(id => id.Value, val => UserId.From(val))
            .IsRequired()
            .HasColumnName("user_id");

        builder.Property(d => d.Type)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired()
            .HasColumnName("type");

        builder.Property(d => d.StorageKey)
            .HasMaxLength(500)
            .IsRequired()
            .HasColumnName("storage_key");

        builder.Property(d => d.VerificationStatus)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired()
            .HasColumnName("verification_status");

        builder.Property(d => d.RejectReason)
            .HasMaxLength(500)
            .HasColumnName("reject_reason");

        builder.Property(d => d.LicenseClass)
            .HasConversion<string>()
            .HasMaxLength(16)
            .HasColumnName("license_class");

        builder.Property(d => d.DocumentNumber)
            .HasMaxLength(64)
            .HasColumnName("document_number");

        builder.HasIndex(d => new { d.UserId, d.Type }, "IX_identity_documents_user_id_type_non_gplx")
            .IsUnique()
            .HasFilter("type <> 'GPLX'");

        builder.HasIndex(d => new { d.UserId, d.Type, d.LicenseClass }, "IX_identity_documents_user_id_gplx_class")
            .IsUnique()
            .HasFilter("type = 'GPLX' AND license_class IS NOT NULL");

        builder.HasIndex(d => new { d.UserId, d.Type }, "IX_identity_documents_user_id_gplx_unclassified")
            .IsUnique()
            .HasFilter("type = 'GPLX' AND license_class IS NULL");
    }
}
