using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using LedgerSudoku.Core.Data;

namespace LedgerSudoku.Core.Users;

// The only source of names shown to other players. It never returns an email address or a user id.
public static partial class PublicDisplayName
{
    public const string FallbackPrefix = "Player-";

    private const string UnsetNamePlaceholder = "unknown";
    private const string FallbackHashScope = "ledger-sudoku:public-name:";
    private const string FallbackAlphabet = "0123456789abcdefghjkmnpqrstvwxyz";
    private const int FallbackCodeLength = 8;

    // Shorter ids exist only in Development, where a name may contain one by chance.
    private const int MinOidLengthForContainsCheck = 16;

    public static string From(string? name, string oid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(oid);

        string cleaned = Clean(name);
        return IsPublishable(cleaned, oid) ? Truncate(cleaned) : CreateFallback(oid);
    }

    private static string Clean(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        // Hidden characters go first, so they cannot split a pattern that the checks look for.
        // Reading runes also replaces broken surrogates, which Normalize would reject.
        var visible = new StringBuilder(name.Length);
        foreach (Rune rune in name.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune))
            {
                visible.Append(' ');
            }
            else if (!IsHidden(rune))
            {
                visible.Append(rune.ToString());
            }
        }

        // NFKC turns look-alikes such as a full-width @ into the plain character.
        string normalized = visible.ToString().Normalize(NormalizationForm.FormKC);
        return RepeatedSpaces().Replace(normalized, " ").Trim();
    }

    private static bool IsHidden(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format
        || rune.Value is 0x115F or 0x1160 or 0x2800 or 0x3164 or 0xFFA0;

    private static bool IsPublishable(string name, string oid)
    {
        if (!name.EnumerateRunes().Any(IsVisible)
            || name.Contains('@')
            || string.Equals(name, UnsetNamePlaceholder, StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, oid, StringComparison.OrdinalIgnoreCase)
            || GuidPattern().IsMatch(name))
        {
            return false;
        }

        string compactOid = LettersAndDigits(oid);
        return compactOid.Length < MinOidLengthForContainsCheck
            || !LettersAndDigits(name).Contains(compactOid, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsVisible(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is not (
            UnicodeCategory.SpaceSeparator
            or UnicodeCategory.NonSpacingMark
            or UnicodeCategory.SpacingCombiningMark
            or UnicodeCategory.EnclosingMark);

    private static string LettersAndDigits(string value) =>
        string.Concat(value.Where(char.IsLetterOrDigit));

    private static string Truncate(string name)
    {
        if (name.Length <= GameConstants.MaxDisplayNameLength)
        {
            return name;
        }

        int cut = GameConstants.MaxDisplayNameLength;
        if (char.IsHighSurrogate(name[cut - 1]))
        {
            cut--;
        }

        return name[..cut].TrimEnd();
    }

    private static string CreateFallback(string oid)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(FallbackHashScope + oid.ToLowerInvariant()));

        return FallbackPrefix + string.Create(FallbackCodeLength, hash, static (code, bytes) =>
        {
            for (int i = 0; i < code.Length; i++)
            {
                code[i] = FallbackAlphabet[bytes[i] % FallbackAlphabet.Length];
            }
        });
    }

    [GeneratedRegex(" {2,}")]
    private static partial Regex RepeatedSpaces();

    [GeneratedRegex("(?<![0-9a-f])[0-9a-f]{8}-?[0-9a-f]{4}-?[0-9a-f]{4}-?[0-9a-f]{4}-?[0-9a-f]{12}(?![0-9a-f])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GuidPattern();
}
