using System.Diagnostics.CodeAnalysis;

namespace LedgerSudoku.Core.Engine;

public static class GridFormat
{
    public const int GridLength = Board.CellCount;

    public static int[] Parse(string grid)
    {
        ArgumentNullException.ThrowIfNull(grid);

        if (grid.Length != GridLength)
        {
            throw new ArgumentException(
                $"Grid string must be exactly {GridLength} characters, got {grid.Length}.",
                nameof(grid));
        }

        var cells = new int[GridLength];
        for (int i = 0; i < GridLength; i++)
        {
            char ch = grid[i];
            if (ch < '0' || ch > '9')
            {
                throw new ArgumentException(
                    $"Grid string contains invalid character '{ch}' at index {i}. Expected digits '0'..'9'.",
                    nameof(grid));
            }

            cells[i] = ch - '0';
        }

        return cells;
    }

    public static bool TryParse(string? grid, [NotNullWhen(true)] out int[]? cells)
    {
        if (grid is null || grid.Length != GridLength)
        {
            cells = null;
            return false;
        }

        var parsed = new int[GridLength];
        for (int i = 0; i < GridLength; i++)
        {
            char ch = grid[i];
            if (ch < '0' || ch > '9')
            {
                cells = null;
                return false;
            }

            parsed[i] = ch - '0';
        }

        cells = parsed;
        return true;
    }

    public static string Format(int[] grid)
    {
        Board.ValidateGrid(grid);

        return string.Create(GridLength, grid, static (span, state) =>
        {
            for (int i = 0; i < GridLength; i++)
            {
                span[i] = (char)('0' + state[i]);
            }
        });
    }
}
