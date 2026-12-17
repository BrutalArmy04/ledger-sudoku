using LedgerSudoku.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerSudoku.Core.Data.Configurations;

public sealed class DailyPuzzleConfiguration : IEntityTypeConfiguration<DailyPuzzle>
{
    public void Configure(EntityTypeBuilder<DailyPuzzle> builder)
    {
        var difficultiesSql = string.Join(", ", GameConstants.OrderedDifficulties.Select(d => $"'{d}'"));

        builder.ToTable("DailyPuzzles", t =>
        {
            t.HasCheckConstraint(
                "CK_DailyPuzzles_Id_NotEmpty",
                "[Id] <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint(
                "CK_DailyPuzzles_Difficulty",
                $"[Difficulty] IN ({difficultiesSql})");
            t.HasCheckConstraint(
                "CK_DailyPuzzles_Clues",
                "[Clues] COLLATE Latin1_General_BIN NOT LIKE '%[^0-9]%'");
            t.HasCheckConstraint(
                "CK_DailyPuzzles_Solution",
                "[Solution] COLLATE Latin1_General_BIN NOT LIKE '%[^1-9]%'");
            t.HasCheckConstraint(
                "CK_DailyPuzzles_ClueCount",
                $"[ClueCount] >= {DailyConstants.MinClueCount} AND [ClueCount] <= {DailyConstants.MaxClueCount}");
        });

        builder.HasKey(p => p.Id)
            .HasName(DailyConstants.DailyPuzzlesPrimaryKeyName);

        builder.Property(p => p.Id)
            .ValueGeneratedNever();

        builder.Property(p => p.PuzzleDate)
            .HasColumnType("date")
            .IsRequired();

        builder.HasIndex(p => p.PuzzleDate)
            .IsUnique()
            .HasDatabaseName(DailyConstants.DailyPuzzlesDateUniqueIndexName);

        builder.Property(p => p.Difficulty)
            .HasMaxLength(GameConstants.MaxDifficultyLength)
            .IsRequired();

        builder.Property(p => p.Clues)
            .HasColumnType($"char({DailyConstants.GridLength})")
            .HasMaxLength(DailyConstants.GridLength)
            .IsUnicode(false)
            .IsFixedLength()
            .IsRequired();

        builder.Property(p => p.Solution)
            .HasColumnType($"char({DailyConstants.GridLength})")
            .HasMaxLength(DailyConstants.GridLength)
            .IsUnicode(false)
            .IsFixedLength()
            .IsRequired();

        builder.Property(p => p.ClueCount)
            .IsRequired();

        builder.Property(p => p.BlobArchivePath)
            .HasMaxLength(DailyConstants.MaxBlobArchivePathLength)
            .IsRequired();

        builder.Property(p => p.CreatedAtUtc)
            .HasColumnType("datetime2")
            .IsRequired();
    }
}
