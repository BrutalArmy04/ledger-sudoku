using System.Numerics;

namespace LedgerSudoku.Core.Engine;

public sealed record GeneratedPuzzle(
    int[] Puzzle,
    int[] Solution,
    Difficulty Difficulty,
    int ClueCount);

/// <summary>
/// Generates uniquely solvable Sudoku puzzles using an injected <see cref="Random"/> instance.
/// This class is not thread-safe because <see cref="Random"/> is not thread-safe;
/// use one instance per caller.
/// </summary>
public sealed class PuzzleGenerator(Random random)
{
    private const int MaxRefinementAttempts = 30;
    private const int MaxCandidates = 4;

    private readonly Random _random = random ?? throw new ArgumentNullException(nameof(random));

    public GeneratedPuzzle GenerateOnce(Difficulty requested)
    {
        if (!DifficultyGrader.MinCluesByDifficulty.TryGetValue(requested, out int minClues))
        {
            throw new ArgumentOutOfRangeException(nameof(requested), requested, "Unknown difficulty.");
        }

        int[] solved = GenerateSolvedBoard();
        int[] puzzle = Board.CloneGrid(solved);

        var cellOrder = new int[Board.CellCount];
        for (int i = 0; i < cellOrder.Length; i++)
        {
            cellOrder[i] = i;
        }

        ShuffleInPlace(cellOrder);

        int clueCount = Board.CellCount;
        for (int i = 0; i < cellOrder.Length; i++)
        {
            if (clueCount <= minClues)
            {
                break;
            }

            int cell = cellOrder[i];
            int backup = puzzle[cell];
            puzzle[cell] = 0;
            if (BacktrackingSolver.CountSolutions(puzzle, 2) == 1)
            {
                clueCount--;
            }
            else
            {
                puzzle[cell] = backup;
            }
        }

        // Try to refine toward exact target difficulty by digging a bit further if possible
        Difficulty actualDifficulty = DifficultyGrader.Grade(puzzle);
        int attempts = 0;
        Span<int> remainingBuffer = stackalloc int[Board.CellCount];

        while (actualDifficulty < requested
            && clueCount > minClues - 4
            && attempts < MaxRefinementAttempts)
        {
            int remainingCount = 0;
            for (int i = 0; i < cellOrder.Length; i++)
            {
                int cell = cellOrder[i];
                if (puzzle[cell] != 0)
                {
                    remainingBuffer[remainingCount++] = cell;
                }
            }

            Span<int> remaining = remainingBuffer[..remainingCount];
            ShuffleInPlace(remaining);

            bool dug = false;
            for (int i = 0; i < remaining.Length; i++)
            {
                int cell = remaining[i];
                int backup = puzzle[cell];
                puzzle[cell] = 0;
                if (BacktrackingSolver.CountSolutions(puzzle, 2) == 1)
                {
                    clueCount--;
                    dug = true;
                    break;
                }
                else
                {
                    puzzle[cell] = backup;
                }
            }

            attempts++;
            if (!dug)
            {
                break;
            }

            actualDifficulty = DifficultyGrader.Grade(puzzle);
        }

        return new GeneratedPuzzle(puzzle, solved, actualDifficulty, clueCount);
    }

    public GeneratedPuzzle Generate(Difficulty requested)
    {
        if (!DifficultyGrader.MinCluesByDifficulty.ContainsKey(requested))
        {
            throw new ArgumentOutOfRangeException(nameof(requested), requested, "Unknown difficulty.");
        }

        int targetIdx = (int)requested;
        GeneratedPuzzle? best = null;
        int bestDist = int.MaxValue;

        for (int i = 0; i < MaxCandidates; i++)
        {
            GeneratedPuzzle candidate = GenerateOnce(requested);
            int dist = Math.Abs((int)candidate.Difficulty - targetIdx);
            if (dist == 0)
            {
                return candidate;
            }

            if (dist < bestDist)
            {
                bestDist = dist;
                best = candidate;
            }
        }

        return best!;
    }

    private int[] GenerateSolvedBoard()
    {
        int[] grid = Board.EmptyGrid();
        FillBoard(grid);
        return grid;
    }

    private bool FillBoard(int[] grid)
    {
        int emptyCell = -1;
        for (int cell = 0; cell < Board.CellCount; cell++)
        {
            if (grid[cell] == 0)
            {
                emptyCell = cell;
                break;
            }
        }

        if (emptyCell == -1)
        {
            return true;
        }

        int mask = Board.CandidateMask(grid, emptyCell);
        Span<int> opts = stackalloc int[Board.Size];
        int count = 0;
        uint remaining = (uint)mask;
        while (remaining != 0)
        {
            int digit = BitOperations.TrailingZeroCount(remaining);
            remaining &= remaining - 1;
            opts[count++] = digit;
        }

        Span<int> shuffled = opts[..count];
        ShuffleInPlace(shuffled);

        for (int i = 0; i < shuffled.Length; i++)
        {
            grid[emptyCell] = shuffled[i];
            if (FillBoard(grid))
            {
                return true;
            }

            grid[emptyCell] = 0;
        }

        return false;
    }

    private void ShuffleInPlace(Span<int> values)
    {
        for (int i = values.Length - 1; i > 0; i--)
        {
            int j = _random.Next(i + 1);
            (values[i], values[j]) = (values[j], values[i]);
        }
    }
}
