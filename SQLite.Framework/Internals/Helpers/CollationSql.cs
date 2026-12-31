namespace SQLite.Framework.Internals.Helpers;

internal static class CollationSql
{
    public static string? GetName(SQLiteCollation collation, string? name = null)
    {
        if (name != null)
        {
            if (collation != SQLiteCollation.Inherit)
            {
                throw new ArgumentException("Choose either a built-in collation or a collation name for each index column.");
            }

            return ValidateName(name);
        }

        return collation switch
        {
            SQLiteCollation.Inherit => null,
            SQLiteCollation.Binary => "BINARY",
            SQLiteCollation.NoCase => "NOCASE",
            SQLiteCollation.Rtrim => "RTRIM",
            _ => throw new ArgumentOutOfRangeException(nameof(collation), collation, null),
        };
    }

    public static string ValidateName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        CommonHelpers.EnsureNoNul(name, "collation name");
        return name;
    }

    public static string Clause(string? name)
    {
        return name switch
        {
            null => string.Empty,
            "BINARY" or "NOCASE" or "RTRIM" => " COLLATE " + name,
            _ => " COLLATE " + IdentifierGuard.Quote(name),
        };
    }

    public static bool NamesEqual(string left, string right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (int i = 0; i < left.Length; i++)
        {
            if (FoldAscii(left[i]) != FoldAscii(right[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static char FoldAscii(char value)
    {
        return char.IsAsciiLetterUpper(value) ? char.ToLowerInvariant(value) : value;
    }
}
