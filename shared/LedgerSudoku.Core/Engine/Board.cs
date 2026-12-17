using System.Numerics;

namespace LedgerSudoku.Core.Engine;

public static class Board
{
    public const int Size = 9;
    public const int Box = 3;
    public const int CellCount = Size * Size;
    internal const int AllDigitsMask = 0b_11_1111_1110; // bits 1..9

    // Deduplicated to 20 unique peers per cell in JS first-occurrence order (row, col, remaining box).
    // Safe because every call site in sudoku.js (candidates line 35, recomputeNotesAround line 117,
    // isValidPlacement line 418) performs commutative, idempotent set/boolean operations over peers.
    private static readonly int[][] PeersTable = BuildPeersTable();

    // 27 units in exact JS units() order (lines 132-145): 9 rows, 9 cols, 9 boxes (row-major).
    internal static readonly int[][] Units = BuildUnits();

    public static int[] EmptyGrid() => new int[CellCount];

    public static int[] CloneGrid(int[] grid)
    {
        ValidateGrid(grid);
        return (int[])grid.Clone();
    }

    public static ReadOnlySpan<int> Peers(int cellIndex)
    {
        ValidateCellIndex(cellIndex);
        return PeersTable[cellIndex];
    }

    public static ReadOnlySpan<int> Peers(int row, int col)
    {
        ValidateCoordinates(row, col);
        return PeersTable[row * Size + col];
    }

    public static int[] Candidates(int[] grid, int row, int col)
    {
        ValidateGrid(grid);
        ValidateCoordinates(row, col);

        int mask = CandidateMask(grid, row * Size + col);
        int count = BitOperations.PopCount((uint)mask);
        if (count == 0)
        {
            return [];
        }

        var result = new int[count];
        int idx = 0;
        uint remaining = (uint)mask;
        while (remaining != 0)
        {
            int digit = BitOperations.TrailingZeroCount(remaining);
            remaining &= remaining - 1;
            result[idx++] = digit;
        }

        return result;
    }

    public static bool IsValidPlacement(int[] grid, int row, int col, int digit)
    {
        ValidateGrid(grid);
        ValidateCoordinates(row, col);

        if (digit == 0)
        {
            return true;
        }

        int[] peers = PeersTable[row * Size + col];
        for (int i = 0; i < peers.Length; i++)
        {
            if (grid[peers[i]] == digit)
            {
                return false;
            }
        }

        return true;
    }

    public static bool IsComplete(int[] grid)
    {
        ValidateGrid(grid);
        return IsCompleteUnchecked(grid);
    }

    public static int CountClues(int[] grid)
    {
        ValidateGrid(grid);
        int clues = 0;
        for (int i = 0; i < CellCount; i++)
        {
            if (grid[i] != 0)
            {
                clues++;
            }
        }

        return clues;
    }

    public static bool HasConflicts(int[] grid)
    {
        ValidateGrid(grid);

        for (int u = 0; u < Units.Length; u++)
        {
            int[] unit = Units[u];
            int seen = 0;
            for (int k = 0; k < unit.Length; k++)
            {
                int value = grid[unit[k]];
                if (value == 0)
                {
                    continue;
                }

                int bit = 1 << value;
                if ((seen & bit) != 0)
                {
                    return true;
                }

                seen |= bit;
            }
        }

        return false;
    }

    internal static int CandidateMask(int[] grid, int cellIndex)
    {
        if (grid[cellIndex] != 0)
        {
            return 0;
        }

        int used = 0;
        int[] peers = PeersTable[cellIndex];
        for (int i = 0; i < peers.Length; i++)
        {
            int value = grid[peers[i]];
            if (value != 0)
            {
                used |= 1 << value;
            }
        }

        return AllDigitsMask & ~used;
    }

    internal static bool IsCompleteUnchecked(int[] grid)
    {
        for (int i = 0; i < CellCount; i++)
        {
            if (grid[i] == 0)
            {
                return false;
            }
        }

        return true;
    }

    internal static void ValidateGrid(int[] grid)
    {
        ArgumentNullException.ThrowIfNull(grid);

        if (grid.Length != CellCount)
        {
            throw new ArgumentException(
                $"Grid must have length {CellCount}, got {grid.Length}.",
                nameof(grid));
        }

        for (int i = 0; i < CellCount; i++)
        {
            int value = grid[i];
            if (value < 0 || value > 9)
            {
                throw new ArgumentException(
                    $"Grid contains invalid value {value} at index {i}. Expected 0..9.",
                    nameof(grid));
            }
        }
    }

    private static void ValidateCellIndex(int cellIndex)
    {
        if ((uint)cellIndex >= CellCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(cellIndex),
                cellIndex,
                $"Cell index must be between 0 and {CellCount - 1}.");
        }
    }

    private static void ValidateCoordinates(int row, int col)
    {
        if ((uint)row >= Size)
        {
            throw new ArgumentOutOfRangeException(nameof(row), row, $"Row must be between 0 and {Size - 1}.");
        }

        if ((uint)col >= Size)
        {
            throw new ArgumentOutOfRangeException(nameof(col), col, $"Column must be between 0 and {Size - 1}.");
        }
    }

    private static int[][] BuildPeersTable()
    {
        var table = new int[CellCount][];
        Span<bool> added = stackalloc bool[CellCount];
        for (int r = 0; r < Size; r++)
        {
            for (int c = 0; c < Size; c++)
            {
                int self = r * Size + c;
                var list = new int[20];
                int count = 0;
                added.Clear();

                for (int i = 0; i < Size; i++)
                {
                    if (i != c)
                    {
                        int idx = r * Size + i;
                        added[idx] = true;
                        list[count++] = idx;
                    }

                    if (i != r)
                    {
                        int idx = i * Size + c;
                        added[idx] = true;
                        list[count++] = idx;
                    }
                }

                int br = (r / Box) * Box;
                int bc = (c / Box) * Box;
                for (int i = br; i < br + Box; i++)
                {
                    for (int j = bc; j < bc + Box; j++)
                    {
                        if (i != r || j != c)
                        {
                            int idx = i * Size + j;
                            if (!added[idx])
                            {
                                added[idx] = true;
                                list[count++] = idx;
                            }
                        }
                    }
                }

                table[self] = list;
            }
        }

        return table;
    }

    private static int[][] BuildUnits()
    {
        var units = new int[27][];
        int u = 0;

        for (int r = 0; r < Size; r++)
        {
            var row = new int[Size];
            for (int c = 0; c < Size; c++)
            {
                row[c] = r * Size + c;
            }

            units[u++] = row;
        }

        for (int c = 0; c < Size; c++)
        {
            var col = new int[Size];
            for (int r = 0; r < Size; r++)
            {
                col[r] = r * Size + c;
            }

            units[u++] = col;
        }

        for (int br = 0; br < Size; br += Box)
        {
            for (int bc = 0; bc < Size; bc += Box)
            {
                var box = new int[Size];
                int k = 0;
                for (int r = br; r < br + Box; r++)
                {
                    for (int c = bc; c < bc + Box; c++)
                    {
                        box[k++] = r * Size + c;
                    }
                }

                units[u++] = box;
            }
        }

        return units;
    }
}
