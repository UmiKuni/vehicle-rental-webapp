using CarRental.Modules.Users.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarRental.Modules.Users.Data.Configurations;

public class ExternalLoginConfiguration : IEntityTypeConfiguration<ExternalLogin>
{
    public void Configure(EntityTypeBuilder<ExternalLogin> builder)
    {
        builder.ToTable("user_external_logins");

        builder.HasKey(el => el.Id);
        builder.Property(el => el.Id)
            .ValueGeneratedNever()
            .HasColumnName("id");

        builder.Property(el => el.UserId)
            .HasConversion(id => id.Value, val => UserId.From(val))
            .IsRequired()
            .HasColumnName("user_id");

        builder.Property(el => el.Provider)
            .HasMaxLength(32)
            .IsRequired()
            .HasColumnName("provider");

        builder.Property(el => el.ProviderUserId)
            .HasMaxLength(256)
            .IsRequired()
            .HasColumnName("provider_user_id");

        builder.Property(el => el.Email)
            .HasMaxLength(256)
            .HasColumnName("email");

        builder.Property(el => el.CreatedAt)
            .HasColumnName("created_at");

        builder.HasIndex(el => new { el.Provider, el.ProviderUserId })
            .IsUnique();

        builder.HasIndex(el => new { el.UserId, el.Provider })
            .IsUnique();
    }
}
