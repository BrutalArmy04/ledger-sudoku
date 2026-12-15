using LedgerSudoku.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerSudoku.Core.Data.Configurations;

public sealed class GameConfiguration : IEntityTypeConfiguration<Game>
{
    public void Configure(EntityTypeBuilder<Game> builder)
    {
        var difficultiesSql = string.Join(", ", GameConstants.OrderedDifficulties.Select(d => $"'{d}'"));
        var resultsSql = string.Join(", ", GameConstants.OrderedResults.Select(r => $"'{r}'"));

        builder.ToTable("Games", t =>
        {
            t.HasCheckConstraint(
                "CK_Games_Id_NotEmpty",
                "[Id] <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint(
                "CK_Games_Difficulty",
                $"[Difficulty] IN ({difficultiesSql})");
            t.HasCheckConstraint(
                "CK_Games_Result",
                $"[Result] IN ({resultsSql})");
            t.HasCheckConstraint(
                "CK_Games_Seconds",
                $"[Seconds] >= 0 AND [Seconds] <= {GameConstants.MaxSeconds}");
            t.HasCheckConstraint(
                "CK_Games_Mistakes",
                $"[Mistakes] >= 0 AND [Mistakes] <= {GameConstants.MaxMistakes}");
            t.HasCheckConstraint(
                "CK_Games_HintsUsed",
                $"[HintsUsed] >= 0 AND [HintsUsed] <= {GameConstants.MaxHintsUsed}");
            t.HasCheckConstraint(
                "CK_Games_FinishedAtUtc",
                "[FinishedAtUtc] >= [StartedAtUtc]");
        });

        builder.HasKey(g => g.Id)
            .HasName(GameConstants.GamesPrimaryKeyName);

        builder.Property(g => g.Id)
            .ValueGeneratedNever();

        builder.Property(g => g.UserOid)
            .HasMaxLength(GameConstants.MaxOidLength)
            .IsRequired();

        builder.Property(g => g.Difficulty)
            .HasMaxLength(GameConstants.MaxDifficultyLength)
            .IsRequired();

        builder.Property(g => g.Result)
            .HasMaxLength(GameConstants.MaxResultLength)
            .IsRequired();

        builder.Property(g => g.StartedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired();

        builder.Property(g => g.FinishedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired();

        builder.Property(g => g.Seconds)
            .IsRequired();

        builder.Property(g => g.Mistakes)
            .IsRequired();

        builder.Property(g => g.HintsUsed)
            .IsRequired();

        builder.Property(g => g.DailyPuzzleId)
            .IsRequired(false);

        builder.Property(g => g.ReceivedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired();

        builder.HasOne(g => g.User)
            .WithMany(u => u.Games)
            .HasForeignKey(g => g.UserOid)
            .HasConstraintName("FK_Games_Users_UserOid")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(g => g.DailyPuzzle)
            .WithMany(p => p.Games)
            .HasForeignKey(g => g.DailyPuzzleId)
            .HasConstraintName(DailyConstants.GamesDailyPuzzleForeignKeyName)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(g => new { g.UserOid, g.FinishedAtUtc, g.Id })
            .HasDatabaseName("IX_Games_UserOid_FinishedAtUtc")
            .IsDescending(false, true, true);
    }
}
