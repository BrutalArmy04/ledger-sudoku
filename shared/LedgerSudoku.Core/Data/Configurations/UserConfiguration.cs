using LedgerSudoku.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerSudoku.Core.Data.Configurations;

public sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("Users");

        builder.HasKey(u => u.Oid)
            .HasName(GameConstants.UsersPrimaryKeyName);

        builder.Property(u => u.Oid)
            .HasMaxLength(GameConstants.MaxOidLength)
            .IsRequired();

        builder.Property(u => u.DisplayName)
            .HasMaxLength(GameConstants.MaxDisplayNameLength)
            .IsRequired();

        builder.Property(u => u.CreatedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired();

        builder.Property(u => u.LastSeenAtUtc)
            .HasColumnType("datetime2")
            .IsRequired();
    }
}
