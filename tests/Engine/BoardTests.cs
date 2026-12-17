using LedgerSudoku.Core.Engine;
using Xunit;

namespace LedgerSudoku.Tests.Engine;

public sealed class BoardTests
{
    private const string ValidPartial =
        "000000010400000000020000000000050407008000300001090000300400200050100000000806000";

    private const string ValidSolved =
        "693784512487512936125963874932651487568247391741398625319475268856129743274836159";

    [Theory]
    [InlineData("000000000000000000000000000000000000000000000000000000000000000000000000000000000")]
    [InlineData(ValidPartial)]
    [InlineData(ValidSolved)]
    public void GridFormat_RoundTrip_PreservesExactString(string input)
    {
        int[] parsed = GridFormat.Parse(input);
        Assert.Equal(81, parsed.Length);
        Assert.Equal(input, GridFormat.Format(parsed));

        Assert.True(GridFormat.TryParse(input, out int[]? tryParsed));
        Assert.Equal(parsed, tryParsed);
    }

    [Fact]
    public void GridFormat_Parse_RejectsNull()
    {
        Assert.Throws<ArgumentNullException>(() => GridFormat.Parse(null!));
        Assert.False(GridFormat.TryParse(null, out int[]? parsed));
        Assert.Null(parsed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("000000000")]
    [InlineData("00000000000000000000000000000000000000000000000000000000000000000000000000000000")] // 80
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000000000000000000000")] // 82
    public void GridFormat_RejectsWrongLength(string invalid)
    {
        Assert.Throws<ArgumentException>(() => GridFormat.Parse(invalid));
        Assert.False(GridFormat.TryParse(invalid, out int[]? parsed));
        Assert.Null(parsed);
    }

    [Theory]
    [InlineData('.')]
    [InlineData('a')]
    [InlineData(' ')]
    [InlineData('-')]
    [InlineData('/')]
    [InlineData(':')]
    public void GridFormat_RejectsNonDigitCharacters(char badChar)
    {
        string invalid = new string('0', 40) + badChar + new string('0', 40);
        Assert.Throws<ArgumentException>(() => GridFormat.Parse(invalid));
        Assert.False(GridFormat.TryParse(invalid, out int[]? parsed));
        Assert.Null(parsed);
    }

    [Fact]
    public void HasConflicts_FalseForEmptyPartialAndSolvedGrids()
    {
        Assert.False(Board.HasConflicts(Board.EmptyGrid()));
        Assert.False(Board.HasConflicts(GridFormat.Parse(ValidPartial)));
        Assert.False(Board.HasConflicts(GridFormat.Parse(ValidSolved)));
    }

    [Fact]
    public void HasConflicts_TrueForDuplicateInRowAcrossBoxes()
    {
        int[] grid = Board.EmptyGrid();
        grid[0 * 9 + 0] = 5;
        grid[0 * 9 + 8] = 5;

        Assert.True(Board.HasConflicts(grid));
    }

    [Fact]
    public void HasConflicts_TrueForDuplicateInColumnAcrossBoxes()
    {
        int[] grid = Board.EmptyGrid();
        grid[0 * 9 + 4] = 7;
        grid[8 * 9 + 4] = 7;

        Assert.True(Board.HasConflicts(grid));
    }

    [Fact]
    public void HasConflicts_TrueForDuplicateInBoxDifferentRowAndColumn()
    {
        int[] grid = Board.EmptyGrid();
        grid[3 * 9 + 3] = 9;
        grid[5 * 9 + 5] = 9;

        Assert.True(Board.HasConflicts(grid));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(4, 4)]
    [InlineData(2, 5)]
    [InlineData(8, 8)]
    public void Peers_Has20UniqueValidPeersExcludingSelf(int row, int col)
    {
        int self = row * Board.Size + col;
        int[] peers = Board.Peers(row, col).ToArray();

        Assert.Equal(20, peers.Length);
        Assert.Equal(20, peers.Distinct().Count());
        Assert.DoesNotContain(self, peers);

        int boxRow = row / Board.Box;
        int boxCol = col / Board.Box;
        var expected = new HashSet<int>();
        for (int r = 0; r < Board.Size; r++)
        {
            for (int c = 0; c < Board.Size; c++)
            {
                if (r == row && c == col)
                {
                    continue;
                }

                if (r == row || c == col || (r / Board.Box == boxRow && c / Board.Box == boxCol))
                {
                    expected.Add(r * Board.Size + c);
                }
            }
        }

        Assert.Equal(expected, peers.ToHashSet());
    }

    [Fact]
    public void Difficulty_ToNameAndParse_RoundTripAndRejectUnknown()
    {
        foreach (Difficulty diff in Enum.GetValues<Difficulty>())
        {
            string name = diff.ToName();
            Assert.Equal(diff, DifficultyGrader.Parse(name));
        }

        Assert.Throws<ArgumentException>(() => DifficultyGrader.Parse("Impossible"));
    }
}
