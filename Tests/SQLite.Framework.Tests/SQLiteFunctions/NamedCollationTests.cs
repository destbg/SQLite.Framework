using SQLite.Framework.Enums;
using SQLite.Framework.Extensions;
using SQLite.Framework.Tests.Helpers;
using SQLitePCL;

namespace SQLite.Framework.Tests;

public class NamedCollationTests
{
    [Fact]
    public void CapturedNameIsQuotedAndSearchTextStaysBound()
    {
        const string registered = "Case \"fold\"";
        string collation = registered;
        string search = "O'Brien";
        using TestDatabase db = new();
        db.OpenConnection();
        Assert.Equal(raw.SQLITE_OK, raw.sqlite3_create_collation(db.Handle!, registered, null,
            static (_, left, right) => StringComparer.OrdinalIgnoreCase.Compare(left, right)));
        db.Schema.CreateTable<CollationLabel>();
        List<CollationLabel> rows = Labels();
        db.Table<CollationLabel>().AddRange(rows);
        var matches = db.Table<CollationLabel>().Where(r => SQLiteFunctions.Collate(r.Text, collation) == search);
        SQLiteCommand command = matches.ToSqlCommand();

        Assert.Equal(""""
                     SELECT c0."Id" AS "Id",
                            c0."Text" AS "Text"
                     FROM "CollationLabel" AS c0
                     WHERE (c0."Text" COLLATE "Case ""fold""") = @p1
                     """".Replace("\r\n", "\n"), command.CommandText.Replace("\r\n", "\n"));
        Assert.Equal(search, Assert.Single(command.Parameters).Value);
        Assert.Equal(rows.Where(r => StringComparer.OrdinalIgnoreCase.Equals(r.Text, search)).OrderBy(r => r.Id).Select(r => r.Id),
            matches.OrderBy(r => r.Id).Select(r => r.Id).ToList());
        Assert.Equal(rows.OrderBy(r => r.Text, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Id).Select(r => r.Id),
            db.Table<CollationLabel>().OrderBy(r => SQLiteFunctions.Collate(r.Text, registered)).ThenBy(r => r.Id).Select(r => r.Id).ToList());
    }

    [Fact]
    public void ExplicitBinaryOverridesTheColumnAndInheritUsesItsDefault()
    {
        using ModelTestDatabase db = new(model => model.Entity<CollationLabel>().HasCollation(r => r.Text, "nocase"));
        db.Schema.CreateTable<CollationLabel>();
        List<CollationLabel> rows = Labels();
        db.Table<CollationLabel>().AddRange(rows);

        Assert.Equal(rows.Where(r => r.Text == "a").OrderBy(r => r.Id).Select(r => r.Id),
            db.Table<CollationLabel>().Where(r => SQLiteFunctions.Collate(r.Text, SQLiteCollation.Binary) == "a")
                .OrderBy(r => r.Id).Select(r => r.Id).ToList());
        Assert.Equal(rows.Where(r => StringComparer.OrdinalIgnoreCase.Equals(r.Text, "a")).OrderBy(r => r.Id).Select(r => r.Id),
            db.Table<CollationLabel>().Where(r => SQLiteFunctions.Collate(r.Text, SQLiteCollation.Inherit) == "a")
                .OrderBy(r => r.Id).Select(r => r.Id).ToList());
    }

    [Fact]
    public void CollationDoesNotChangeLikeMatching()
    {
        using TestDatabase db = new();
        db.OpenConnection();
        Assert.Equal(raw.SQLITE_OK, raw.sqlite3_create_collation(db.Handle!, "IGNOREMARKS", null,
            static (_, left, right) => string.CompareOrdinal(left.Replace('é', 'e'), right.Replace('é', 'e'))));
        db.Schema.CreateTable<CollationLabel>();
        List<CollationLabel> rows = Labels();
        db.Table<CollationLabel>().AddRange(rows);

        Assert.Equal(rows.Where(r => r.Text.Replace('é', 'e') == "cafe").OrderBy(r => r.Id).Select(r => r.Id),
            db.Table<CollationLabel>().Where(r => SQLiteFunctions.Collate(r.Text, "IGNOREMARKS") == "cafe")
                .OrderBy(r => r.Id).Select(r => r.Id).ToList());
        Assert.Equal(rows.Where(r => r.Text.Contains("afe", StringComparison.OrdinalIgnoreCase)).Select(r => r.Id),
            db.Table<CollationLabel>().Where(r => SQLiteFunctions.Collate(r.Text, "IGNOREMARKS").Contains("afe"))
                .Select(r => r.Id).ToList());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("NOCASE\0extra")]
    public void InvalidNamesAreRejectedBeforeExecution(string? name)
    {
        using TestDatabase db = new();
        Assert.ThrowsAny<ArgumentException>(() => db.Table<CollationLabel>()
            .OrderBy(r => SQLiteFunctions.Collate(r.Text, name!)).ToSqlCommand());
    }

    [Fact]
    public void RowDependentNamesAndDirectCallsAreRejected()
    {
        using TestDatabase db = new();
        Assert.Throws<NotSupportedException>(() => db.Table<CollationLabel>()
            .Where(r => SQLiteFunctions.Collate(r.Text, r.Text) == "a").ToSqlCommand());
        Assert.Throws<InvalidOperationException>(() => SQLiteFunctions.Collate("a", "NOCASE"));
    }

    private static List<CollationLabel> Labels()
    {
        string[] labels = ["", "a", "A", "B", "a", "O'BRIEN", "O'Brien", "cafe", "café"];
        return labels.Select((text, i) => new CollationLabel { Id = i - 3, Text = text }).ToList();
    }
}
