using LedgerSudoku.Core.Data;
using LedgerSudoku.Core.Users;
using LedgerSudoku.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerSudoku.Tests.Users;

[Collection(LocalDbCollection.Name)]
public sealed class UserUpserterTests(LocalDbFixture fixture)
{
    [Fact]
    public async Task UpsertAsync_NameOver100Chars_TruncatesToMaxLength()
    {
        string oid = $"upsert-long-{Guid.NewGuid():N}";
        string longName = new string('a', 150);
        DateTime nowUtc = new(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);

        await using (var db = fixture.CreateDbContext())
        {
            await UserUpserter.UpsertAsync(db, oid, longName, nowUtc);
        }

        await using (var db = fixture.CreateDbContext())
        {
            var stored = await db.Users.AsNoTracking().SingleAsync(u => u.Oid == oid);
            Assert.Equal(GameConstants.MaxDisplayNameLength, stored.DisplayName.Length);
            Assert.Equal(new string('a', 100), stored.DisplayName);
            Assert.Equal(nowUtc, stored.CreatedAtUtc);
            Assert.Equal(nowUtc, stored.LastSeenAtUtc);
        }
    }

    [Fact]
    public async Task UpsertAsync_LeadingAndTrailingSpaces_TrimsDisplayName()
    {
        string oid = $"upsert-trim-{Guid.NewGuid():N}";
        DateTime nowUtc = new(2026, 12, 15, 12, 1, 0, DateTimeKind.Utc);

        await using (var db = fixture.CreateDbContext())
        {
            await UserUpserter.UpsertAsync(db, oid, "   Alice Smith \t\r\n ", nowUtc);
        }

        await using (var db = fixture.CreateDbContext())
        {
            var stored = await db.Users.AsNoTracking().SingleAsync(u => u.Oid == oid);
            Assert.Equal("Alice Smith", stored.DisplayName);
        }
    }

    [Fact]
    public async Task UpsertAsync_SurrogatePairAtBoundary_DoesNotSplitSurrogatePair()
    {
        string oid = $"upsert-surrogate-{Guid.NewGuid():N}";
        // 99 ASCII chars + 2-char UTF-16 surrogate pair ("😀") -> char 99 is high surrogate, char 100 is low surrogate
        string nameWithBoundaryEmoji = new string('a', 99) + "\U0001F600";
        Assert.Equal(101, nameWithBoundaryEmoji.Length);
        DateTime nowUtc = new(2026, 12, 15, 12, 2, 0, DateTimeKind.Utc);

        await using (var db = fixture.CreateDbContext())
        {
            await UserUpserter.UpsertAsync(db, oid, nameWithBoundaryEmoji, nowUtc);
        }

        await using (var db = fixture.CreateDbContext())
        {
            var stored = await db.Users.AsNoTracking().SingleAsync(u => u.Oid == oid);
            Assert.Equal(99, stored.DisplayName.Length);
            Assert.Equal(new string('a', 99), stored.DisplayName);
            Assert.False(char.IsSurrogate(stored.DisplayName[^1]));
        }
    }

    [Fact]
    public async Task UpsertAsync_TruncationLandingOnSpace_TrimsTrailingSpace()
    {
        string oid = $"upsert-trail-{Guid.NewGuid():N}";
        string name = new string('a', 99) + " b";
        Assert.Equal(101, name.Length);
        DateTime nowUtc = new(2026, 12, 15, 12, 2, 30, DateTimeKind.Utc);

        await using (var db = fixture.CreateDbContext())
        {
            await UserUpserter.UpsertAsync(db, oid, name, nowUtc);
        }

        await using (var db = fixture.CreateDbContext())
        {
            var stored = await db.Users.AsNoTracking().SingleAsync(u => u.Oid == oid);
            Assert.Equal(new string('a', 99), stored.DisplayName);
        }
    }

    [Fact]
    public async Task UpsertAsync_WhitespaceOnlyName_StoresGeneratedNameInsteadOfOid()
    {
        string oid = $"upsert-blank-{Guid.NewGuid():N}";
        DateTime nowUtc = new(2026, 12, 15, 12, 3, 0, DateTimeKind.Utc);

        await using (var db = fixture.CreateDbContext())
        {
            await UserUpserter.UpsertAsync(db, oid, "   \t  ", nowUtc);
        }

        await using (var db = fixture.CreateDbContext())
        {
            var stored = await db.Users.AsNoTracking().SingleAsync(u => u.Oid == oid);
            Assert.Equal(PublicDisplayName.From(null, oid), stored.DisplayName);
            Assert.DoesNotContain(oid, stored.DisplayName, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task UpsertAsync_SecondCall_UpdatesDisplayNameAndLastSeenAtUtcWithoutChangingCreatedAtUtc()
    {
        string oid = $"upsert-update-{Guid.NewGuid():N}";
        DateTime firstUtc = new(2026, 12, 15, 12, 4, 0, DateTimeKind.Utc);
        DateTime secondUtc = new(2026, 12, 15, 12, 34, 0, DateTimeKind.Utc);

        await using (var db = fixture.CreateDbContext())
        {
            await UserUpserter.UpsertAsync(db, oid, "Alice", firstUtc);
        }

        await using (var db = fixture.CreateDbContext())
        {
            await UserUpserter.UpsertAsync(db, oid, "  Alice Updated  ", secondUtc);
        }

        await using (var db = fixture.CreateDbContext())
        {
            var stored = await db.Users.AsNoTracking().SingleAsync(u => u.Oid == oid);
            Assert.Equal("Alice Updated", stored.DisplayName);
            Assert.Equal(firstUtc, stored.CreatedAtUtc);
            Assert.Equal(secondUtc, stored.LastSeenAtUtc);
        }
    }
}
