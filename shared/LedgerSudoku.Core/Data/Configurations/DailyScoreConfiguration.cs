using LedgerSudoku.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerSudoku.Core.Data.Configurations;

public sealed class DailyScoreConfiguration : IEntityTypeConfiguration<DailyScore>
{
    public void Configure(EntityTypeBuilder<DailyScore> builder)
    {
        builder.ToTable("DailyScores", t =>
        {
            t.HasCheckConstraint(
                "CK_DailyScores_Id_NotEmpty",
                "[Id] <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint(
                "CK_DailyScores_GameId_NotEmpty",
                "[GameId] <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint(
                "CK_DailyScores_ServerElapsedSeconds",
                $"[ServerElapsedSeconds] >= 0 AND [ServerElapsedSeconds] <= {DailyConstants.MaxServerElapsedSeconds}");
            t.HasCheckConstraint(
                "CK_DailyScores_ClientSeconds",
                $"[ClientSeconds] >= 0 AND [ClientSeconds] <= {DailyConstants.MaxClientSeconds}");
        });

        builder.HasKey(s => s.Id)
            .HasName(DailyConstants.DailyScoresPrimaryKeyName);

        builder.Property(s => s.Id)
            .ValueGeneratedNever();

        builder.Property(s => s.GameId)
            .IsRequired();

        builder.Property(s => s.DailyPuzzleId)
            .IsRequired();

        builder.Property(s => s.UserOid)
            .HasMaxLength(GameConstants.MaxOidLength)
            .IsRequired();

        builder.Property(s => s.ServerElapsedSeconds)
            .IsRequired();

        builder.Property(s => s.ClientSeconds)
            .IsRequired();

        builder.Property(s => s.SubmittedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired();

        builder.Property(s => s.VerifiedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired();

        builder.HasIndex(s => s.GameId)
            .IsUnique()
            .HasDatabaseName(DailyConstants.DailyScoresGameIdUniqueIndexName);

        builder.HasIndex(s => new { s.DailyPuzzleId, s.UserOid })
            .IsUnique()
            .HasDatabaseName(DailyConstants.DailyScoresPuzzleUserUniqueIndexName);

        builder.HasIndex(s => new { s.DailyPuzzleId, s.ServerElapsedSeconds, s.SubmittedAtUtc })
            .HasDatabaseName(DailyConstants.DailyScoresLeaderboardIndexName)
            .IncludeProperties(s => new { s.UserOid });

        builder.HasOne(s => s.DailyPuzzle)
            .WithMany(p => p.Scores)
            .HasForeignKey(s => s.DailyPuzzleId)
            .HasConstraintName("FK_DailyScores_DailyPuzzles_DailyPuzzleId")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(s => s.User)
            .WithMany(u => u.DailyScores)
            .HasForeignKey(s => s.UserOid)
            .HasConstraintName("FK_DailyScores_Users_UserOid")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
