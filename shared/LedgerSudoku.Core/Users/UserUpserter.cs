using LedgerSudoku.Core.Data;
using LedgerSudoku.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace LedgerSudoku.Core.Users;

public static class UserUpserter
{
    public static async Task UpsertAsync(
        AppDbContext db,
        string oid,
        string displayName,
        DateTime nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentException.ThrowIfNullOrWhiteSpace(oid);

        string normalizedName = NormalizeDisplayName(displayName, oid);

        var updated = await db.Users
            .Where(u => u.Oid == oid)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(u => u.DisplayName, normalizedName)
                    .SetProperty(u => u.LastSeenAtUtc, nowUtc),
                ct);

        if (updated > 0)
        {
            return;
        }

        var user = new User
        {
            Oid = oid,
            DisplayName = normalizedName,
            CreatedAtUtc = nowUtc,
            LastSeenAtUtc = nowUtc
        };

        db.Users.Add(user);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (SqlExceptionHelper.IsUniqueViolation<User>(ex, GameConstants.UsersPrimaryKeyName))
        {
            db.Entry(user).State = EntityState.Detached;

            await db.Users
                .Where(u => u.Oid == oid)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(u => u.DisplayName, normalizedName)
                        .SetProperty(u => u.LastSeenAtUtc, nowUtc),
                    ct);
        }
    }

    internal static string NormalizeDisplayName(string? displayName, string oid)
    {
        string? trimmed = displayName?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return oid;
        }

        if (trimmed.Length <= GameConstants.MaxDisplayNameLength)
        {
            return trimmed;
        }

        int cut = GameConstants.MaxDisplayNameLength;
        if (char.IsHighSurrogate(trimmed[cut - 1]))
        {
            cut--;
        }

        return trimmed[..cut].TrimEnd();
    }
}
