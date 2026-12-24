using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using CarRental.Modules.Users.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CarRental.Modules.Users.Data.Configurations;

public class OwnerProfileConfiguration : IEntityTypeConfiguration<OwnerProfile>
{
    private static readonly ValueConverter<List<string>, string> BusinessDocKeysConverter = new(
        keys => JsonSerializer.Serialize(keys, (JsonSerializerOptions?)null),
        json => JsonSerializer.Deserialize<List<string>>(json, (JsonSerializerOptions?)null) ?? new List<string>());

    public void Configure(EntityTypeBuilder<OwnerProfile> builder)
    {
        builder.ToTable("owner_profiles");

        builder.HasKey(op => op.Id);
        builder.Property(op => op.Id)
            .HasConversion(id => id.Value, val => UserId.From(val))
            .HasColumnName("user_id");

        builder.Property(op => op.TaxCode)
            .HasMaxLength(64)
            .IsRequired()
            .HasColumnName("tax_code");

        builder.Property(op => op.ApprovalStatus)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired()
            .HasColumnName("approval_status");

        builder.Property(op => op.RejectReason)
            .HasMaxLength(500)
            .HasColumnName("reject_reason");

        var businessDocKeysComparer = new ValueComparer<List<string>>(
            (left, right) => left!.SequenceEqual(right!, StringComparer.Ordinal),
            value => value!.Aggregate(0, (hash, key) => HashCode.Combine(hash, StringComparer.Ordinal.GetHashCode(key))),
            value => value!.ToList());

        builder.Property<List<string>>("_businessDocKeys")
            .HasConversion(BusinessDocKeysConverter)
            .HasColumnName("business_doc_keys")
            .HasColumnType("jsonb")
            .HasDefaultValueSql("'[]'::jsonb")
            .IsRequired()
            .Metadata.SetValueComparer(businessDocKeysComparer);
    }
}
