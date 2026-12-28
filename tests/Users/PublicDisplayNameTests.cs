using LedgerSudoku.Core.Data;
using LedgerSudoku.Core.Users;
using Xunit;

namespace LedgerSudoku.Tests.Users;

public sealed class PublicDisplayNameTests
{
    private const string Oid = "3f2504e0-4f89-41d3-9a0c-0305e82c3301";
    private const string OtherGuid = "7c9e6679-7425-40de-944b-e07fc1f90ae7";

    [Theory]
    [InlineData("Alice", "Alice")]
    [InlineData("  Ana   Maria\t\r\n ", "Ana Maria")]
    [InlineData("Ștefan Țânțar", "Ștefan Țânțar")]
    [InlineData("李小龙", "李小龙")]
    [InlineData("🎲", "🎲")]
    [InlineData("Bob: Player 2", "Bob: Player 2")]
    [InlineData("Al\u200Bice\u202E", "Alice")]
    [InlineData("\uFF21lice", "Alice")]
    [InlineData("Unknown Soldier", "Unknown Soldier")]
    [InlineData("Player-abc", "Player-abc")]
    public void From_OrdinaryName_IsCleanedAndKept(string name, string expected) =>
        Assert.Equal(expected, PublicDisplayName.From(name, Oid));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t ")]
    [InlineData("\u200B\u200D")]
    [InlineData("\u3164")]
    [InlineData("\u2800")]
    [InlineData("\u0301")]
    [InlineData("unknown")]
    [InlineData(" Unknown ")]
    [InlineData("unk\u200Bnown")]
    [InlineData("ana@example.com")]
    [InlineData("Ana <ana@example.com>")]
    [InlineData("ana\uFF20example.com")]
    [InlineData("ana\uFE6Bexample.com")]
    [InlineData("@ana")]
    [InlineData(Oid)]
    [InlineData("3F2504E0-4F89-41D3-9A0C-0305E82C3301")]
    [InlineData("3f2504e04f8941d39a0c0305e82c3301")]
    [InlineData("{3f2504e0-4f89-41d3-9a0c-0305e82c3301}")]
    [InlineData("user 3f2504e0-4f89-41d3-9a0c-0305e82c3301!")]
    [InlineData("3f2504e0 4f89 41d3 9a0c 0305e82c3301")]
    [InlineData("3f2504e0-\u200B4f89-41d3-9a0c-0305e82c3301")]
    [InlineData("\uFF13f2504e0-4f89-41d3-9a0c-0305e82c3301")]
    [InlineData(OtherGuid)]
    public void From_EmailIdOrBlank_ReturnsGeneratedName(string? name)
    {
        string result = PublicDisplayName.From(name, Oid);

        Assert.Matches("^Player-[0-9a-hjkmnp-tv-z]{8}$", result);
        Assert.Equal(PublicDisplayName.From(null, Oid), result);
    }

    [Fact]
    public void From_GeneratedName_IsStableAndDiffersPerUser()
    {
        string name = PublicDisplayName.From(null, Oid);

        // A fixed value: changing the algorithm would rename existing players.
        Assert.Equal("Player-20zr91zg", name);
        Assert.Equal(name, PublicDisplayName.From(null, Oid.ToUpperInvariant()));
        Assert.NotEqual(name, PublicDisplayName.From(null, OtherGuid));
    }

    [Fact]
    public void From_EmailBeyondTheLengthLimit_IsStillFound() =>
        Assert.StartsWith(PublicDisplayName.FallbackPrefix, PublicDisplayName.From(new string('a', 120) + "@example.com", Oid));

    [Fact]
    public void From_NameThatGrowsWhenNormalized_FitsTheColumn()
    {
        string result = PublicDisplayName.From(new string('\uFDFA', 60), Oid);

        Assert.InRange(result.Length, 1, GameConstants.MaxDisplayNameLength);
    }

    [Fact]
    public void From_BrokenSurrogate_DoesNotThrow() =>
        Assert.Equal("Al\uFFFDice", PublicDisplayName.From("Al" + '\uD83D' + "ice", Oid));

    [Fact]
    public void From_ShortDevelopmentId_RejectsOnlyAnExactMatch()
    {
        Assert.Equal("Alice", PublicDisplayName.From("Alice", "a"));
        Assert.StartsWith(PublicDisplayName.FallbackPrefix, PublicDisplayName.From("DEV-ALICE", "dev-alice"));
    }

    [Theory]
    [InlineData("  Ana   Maria ")]
    [InlineData("ana@example.com")]
    [InlineData("\uFDFA\uFDFA\uFDFA\uFDFA\uFDFA\uFDFA\uFDFA\uFDFA")]
    public void From_AppliedTwice_GivesTheSameName(string name)
    {
        string once = PublicDisplayName.From(name, Oid);

        Assert.Equal(once, PublicDisplayName.From(once, Oid));
    }
}
