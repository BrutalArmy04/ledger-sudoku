using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace LedgerSudoku.Core.Engine;

public static class BacktrackingSolver
{
    public static int CountSolutions(int[] grid, int cap = 2)
    {
        int[] g = Board.CloneGrid(grid);
        int count = 0;
        CountBacktrack(g, cap, ref count);
        return count;
    }

    public static bool TrySolve(int[] grid, [NotNullWhen(true)] out int[]? solution)
    {
        int[] g = Board.CloneGrid(grid);
        if (SolveBacktrack(g))
        {
            solution = g;
            return true;
        }

        solution = null;
        return false;
    }

    private static void CountBacktrack(int[] g, int cap, ref int count)
    {
        if (count >= cap)
        {
            return;
        }

        int bestCell = -1;
        int bestLen = 10;
        int bestMask = 0;

        for (int cell = 0; cell < Board.CellCount; cell++)
        {
            if (g[cell] == 0)
            {
                int mask = Board.CandidateMask(g, cell);
                int len = BitOperations.PopCount((uint)mask);
                if (len < bestLen)
                {
                    bestLen = len;
                    bestCell = cell;
                    bestMask = mask;
                    if (len == 0)
                    {
                        break;
                    }
                }
            }
        }

        if (bestCell == -1)
        {
            count++;
            return;
        }

        if (bestLen == 0)
        {
            return;
        }

        uint remaining = (uint)bestMask;
        while (remaining != 0)
        {
            int n = BitOperations.TrailingZeroCount(remaining);
            remaining &= remaining - 1;
            g[bestCell] = n;
            CountBacktrack(g, cap, ref count);
            g[bestCell] = 0;
            if (count >= cap)
            {
                return;
            }
        }
    }

    private static bool SolveBacktrack(int[] g)
    {
        int bestCell = -1;
        int bestLen = 10;
        int bestMask = 0;

        for (int cell = 0; cell < Board.CellCount; cell++)
        {
            if (g[cell] != 0)
            {
                continue;
            }

            int mask = Board.CandidateMask(g, cell);
            if (mask == 0)
            {
                return false;
            }

            int len = BitOperations.PopCount((uint)mask);
            if (len < bestLen)
            {
                bestLen = len;
                bestCell = cell;
                bestMask = mask;
            }
        }

        if (bestCell == -1)
        {
            return true;
        }

        uint remaining = (uint)bestMask;
        while (remaining != 0)
        {
            int n = BitOperations.TrailingZeroCount(remaining);
            remaining &= remaining - 1;
            g[bestCell] = n;
            if (SolveBacktrack(g))
            {
                return true;
            }
        }

        g[bestCell] = 0;
        return false;
    }
}
