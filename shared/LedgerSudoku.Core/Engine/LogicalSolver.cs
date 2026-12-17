using System.Numerics;

namespace LedgerSudoku.Core.Engine;

public readonly record struct LogicalSolveResult(bool Solved, IReadOnlySet<string> Techniques);

public static class LogicalSolver
{
    public const string NakedSingle = "Naked Single";
    public const string HiddenSingle = "Hidden Single";
    public const string NakedPairs = "Naked Pairs";
    public const string PointingPairs = "Pointing Pairs";

    private const int MaxIter = 400;

    public static LogicalSolveResult LogicalSolve(int[] grid)
    {
        int[] g = Board.CloneGrid(grid);
        var techniques = new HashSet<string>(StringComparer.Ordinal);
        var notes = new int[Board.CellCount];

        for (int cell = 0; cell < Board.CellCount; cell++)
        {
            notes[cell] = Board.CandidateMask(g, cell);
        }

        int[][] units = Board.Units;
        Span<int> empties = stackalloc int[Board.Size];

        bool progress = true;
        int iterations = 0;

        while (progress && !Board.IsCompleteUnchecked(g) && iterations < MaxIter)
        {
            progress = false;
            iterations++;

            // Naked Single
            for (int cell = 0; cell < Board.CellCount; cell++)
            {
                if (g[cell] == 0 && BitOperations.PopCount((uint)notes[cell]) == 1)
                {
                    int digit = BitOperations.TrailingZeroCount((uint)notes[cell]);
                    Place(g, notes, cell, digit);
                    techniques.Add(NakedSingle);
                    progress = true;
                }
            }

            if (progress)
            {
                continue;
            }

            // Hidden Single
            for (int u = 0; u < units.Length; u++)
            {
                int[] unit = units[u];
                for (int n = 1; n <= 9; n++)
                {
                    int bit = 1 << n;
                    int foundCell = -1;
                    int count = 0;

                    for (int k = 0; k < unit.Length; k++)
                    {
                        int cell = unit[k];
                        if (g[cell] == 0 && (notes[cell] & bit) != 0)
                        {
                            foundCell = cell;
                            count++;
                            if (count > 1)
                            {
                                break;
                            }
                        }
                    }

                    if (count == 1)
                    {
                        Place(g, notes, foundCell, n);
                        techniques.Add(HiddenSingle);
                        progress = true;
                    }
                }
            }

            if (progress)
            {
                continue;
            }

            // Naked Pair -> eliminate from peers in shared units
            for (int u = 0; u < units.Length; u++)
            {
                int[] unit = units[u];
                int emptyCount = 0;
                for (int k = 0; k < unit.Length; k++)
                {
                    int cell = unit[k];
                    if (g[cell] == 0)
                    {
                        empties[emptyCount++] = cell;
                    }
                }

                for (int i = 0; i < emptyCount; i++)
                {
                    for (int j = i + 1; j < emptyCount; j++)
                    {
                        int cell1 = empties[i];
                        int cell2 = empties[j];
                        int mask1 = notes[cell1];
                        int mask2 = notes[cell2];

                        if (BitOperations.PopCount((uint)mask1) == 2 && mask1 == mask2)
                        {
                            for (int k = 0; k < unit.Length; k++)
                            {
                                int cell = unit[k];
                                if (cell == cell1 || cell == cell2)
                                {
                                    continue;
                                }

                                if (g[cell] == 0)
                                {
                                    int before = notes[cell];
                                    int after = before & ~mask1;
                                    if (after != before)
                                    {
                                        notes[cell] = after;
                                        techniques.Add(NakedPairs);
                                        progress = true;
                                    }
                                }
                            }
                        }
                    }
                }
            }

            if (progress)
            {
                continue;
            }

            // Pointing Pairs/Triples (box -> line elimination)
            for (int n = 1; n <= 9; n++)
            {
                int bit = 1 << n;
                for (int br = 0; br < Board.Size; br += Board.Box)
                {
                    for (int bc = 0; bc < Board.Size; bc += Board.Box)
                    {
                        int cellCount = 0;
                        int rowMask = 0;
                        int colMask = 0;
                        int firstRow = -1;
                        int firstCol = -1;

                        for (int r = br; r < br + Board.Box; r++)
                        {
                            for (int c = bc; c < bc + Board.Box; c++)
                            {
                                int cell = r * Board.Size + c;
                                if (g[cell] == 0 && (notes[cell] & bit) != 0)
                                {
                                    cellCount++;
                                    rowMask |= 1 << r;
                                    colMask |= 1 << c;
                                    firstRow = r;
                                    firstCol = c;
                                }
                            }
                        }

                        if (cellCount == 2 || cellCount == 3)
                        {
                            if (BitOperations.PopCount((uint)rowMask) == 1)
                            {
                                int rowOffset = firstRow * Board.Size;
                                for (int c = 0; c < Board.Size; c++)
                                {
                                    if (c >= bc && c < bc + Board.Box)
                                    {
                                        continue;
                                    }

                                    int cell = rowOffset + c;
                                    if (g[cell] == 0 && (notes[cell] & bit) != 0)
                                    {
                                        notes[cell] &= ~bit;
                                        techniques.Add(PointingPairs);
                                        progress = true;
                                    }
                                }
                            }

                            if (BitOperations.PopCount((uint)colMask) == 1)
                            {
                                for (int r = 0; r < Board.Size; r++)
                                {
                                    if (r >= br && r < br + Board.Box)
                                    {
                                        continue;
                                    }

                                    int cell = r * Board.Size + firstCol;
                                    if (g[cell] == 0 && (notes[cell] & bit) != 0)
                                    {
                                        notes[cell] &= ~bit;
                                        techniques.Add(PointingPairs);
                                        progress = true;
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        return new LogicalSolveResult(Board.IsCompleteUnchecked(g), techniques);
    }

    private static void RecomputeNotesAround(int[] g, int[] notes, int cell)
    {
        int bit = 1 << g[cell];
        ReadOnlySpan<int> peers = Board.Peers(cell);
        for (int i = 0; i < peers.Length; i++)
        {
            int peer = peers[i];
            if (g[peer] == 0)
            {
                notes[peer] &= ~bit;
            }
        }
    }

    private static void Place(int[] g, int[] notes, int cell, int digit)
    {
        g[cell] = digit;
        notes[cell] = 0;
        RecomputeNotesAround(g, notes, cell);
    }
}
