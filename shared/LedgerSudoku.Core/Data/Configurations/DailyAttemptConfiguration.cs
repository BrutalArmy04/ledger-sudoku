using LedgerSudoku.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerSudoku.Core.Data.Configurations;

public sealed class DailyAttemptConfiguration : IEntityTypeConfiguration<DailyAttempt>
{
    public void Configure(EntityTypeBuilder<DailyAttempt> builder)
    {
        builder.ToTable("DailyAttempts");

        builder.HasKey(a => new { a.DailyPuzzleId, a.UserOid })
            .HasName(DailyConstants.DailyAttemptsPrimaryKeyName);

        builder.Property(a => a.UserOid)
            .HasMaxLength(GameConstants.MaxOidLength)
            .IsRequired();

        builder.Property(a => a.StartedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired();

        builder.Property(a => a.SubmittedGameId)
            .IsRequired(false);

        builder.Property(a => a.RejectedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired(false);

        builder.HasOne(a => a.DailyPuzzle)
            .WithMany(p => p.Attempts)
            .HasForeignKey(a => a.DailyPuzzleId)
            .HasConstraintName("FK_DailyAttempts_DailyPuzzles_DailyPuzzleId")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(a => a.User)
            .WithMany(u => u.DailyAttempts)
            .HasForeignKey(a => a.UserOid)
            .HasConstraintName("FK_DailyAttempts_Users_UserOid")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
