using System.ComponentModel.DataAnnotations;
using System.Globalization;
using SQLite.Framework.Attributes;
using SQLite.Framework.Enums;
using SQLite.Framework.Exceptions;
using SQLite.Framework.Tests.Helpers;
using SQLitePCL;

namespace SQLite.Framework.Tests;

public class CollationContact
{
    [Key]
    public int Id { get; set; }

    [Collation("NOACCENT")]
    [Indexed]
    public string? Name { get; set; }

    [Collation(SQLiteCollation.NoCase)]
    [Indexed(CollationName = "NOACCENT", Direction = SQLiteIndexDirection.Descending)]
    public string Code { get; set; } = "";
}

public class CollationLabel
{
    [Key]
    public int Id { get; set; }

    public string Text { get; set; } = "";
}

public class CollationCopy
{
    [Key]
    public int Id { get; set; }

    [Collation(SQLiteCollation.Rtrim)]
    public string? Original { get; set; }

    [Collation(SQLiteCollation.NoCase)]
    public string? Copy { get; set; }
}

public class ColumnCollationTests
{
    [Fact]
    public void AttributesSetDefaultsAndIndexesMayOverrideThem()
    {
        using TestDatabase db = new();
        db.OpenConnection();
        Assert.Equal(raw.SQLITE_OK, raw.sqlite3_create_collation(db.Handle!, "NOACCENT", null,
            static (_, left, right) => CompareNames(left, right)));
        db.Schema.CreateTable<CollationContact>();

        Assert.Equal("CREATE TABLE \"CollationContact\" (\"Id\" INTEGER PRIMARY KEY, \"Name\" TEXT COLLATE \"NOACCENT\" NULL, \"Code\" TEXT COLLATE NOCASE NOT NULL)",
            db.ExecuteScalar<string>("SELECT sql FROM sqlite_master WHERE name = 'CollationContact'"));
        Assert.Equal("CREATE INDEX \"idx_CollationContact_Name\" ON \"CollationContact\" (\"Name\")",
            db.ExecuteScalar<string>("SELECT sql FROM sqlite_master WHERE name = 'idx_CollationContact_Name'"));
        Assert.Equal("CREATE INDEX \"idx_CollationContact_Code\" ON \"CollationContact\" (\"Code\" COLLATE \"NOACCENT\" DESC)",
            db.ExecuteScalar<string>("SELECT sql FROM sqlite_master WHERE name = 'idx_CollationContact_Code'"));
        Assert.Equal("NOACCENT", db.ExecuteScalar<string>("SELECT coll FROM pragma_index_xinfo('idx_CollationContact_Name') WHERE seqno = 0"));
        Assert.True(db.Schema.ValidateModel<CollationContact>().IsValid);

        string?[] names = [null, "", "e", "é", "È", "e\u0301", "E", "e", "F", "a", "Z"];
        List<CollationContact> rows = names.Select((name, i) => new CollationContact
        {
            Id = i - 2,
            Name = name,
            Code = name ?? ""
        }).ToList();
        db.Table<CollationContact>().AddRange(rows);

        Assert.Equal(rows.Where(r => CompareNames(r.Name, "e") == 0).OrderBy(r => r.Id).Select(r => r.Id),
            db.Table<CollationContact>().Where(r => r.Name == "e").OrderBy(r => r.Id).Select(r => r.Id).ToList());
        Assert.Equal(rows.Where(r => r.Name == null).Select(r => r.Id),
            db.Table<CollationContact>().Where(r => r.Name == null).Select(r => r.Id).ToList());
        Assert.Equal(rows.OrderBy(r => r.Name, Comparer<string?>.Create(CompareNames)).ThenBy(r => r.Id).Select(r => r.Id),
            db.Table<CollationContact>().OrderBy(r => r.Name).ThenBy(r => r.Id).Select(r => r.Id).ToList());
        Assert.Equal(rows.Where(r => StringComparer.OrdinalIgnoreCase.Equals(r.Code, "e")).OrderBy(r => r.Id).Select(r => r.Id),
            db.Table<CollationContact>().Where(r => r.Code == "e").OrderBy(r => r.Id).Select(r => r.Id).ToList());
    }

    [Fact]
    public void FluentConfigurationCanReplaceOrClearAnAttribute()
    {
        using ModelTestDatabase db = new(model => model.Entity<CollationCopy>()
            .HasCollation(r => r.Original, SQLiteCollation.Inherit)
            .HasCollation(r => r.Copy, SQLiteCollation.Binary));
        db.Schema.CreateTable<CollationCopy>();

        Assert.Equal("CREATE TABLE \"CollationCopy\" (\"Id\" INTEGER PRIMARY KEY, \"Original\" TEXT NULL, \"Copy\" TEXT COLLATE BINARY NULL)",
            db.ExecuteScalar<string>("SELECT sql FROM sqlite_master WHERE name = 'CollationCopy'"));
        Assert.True(db.Schema.ValidateModel<CollationCopy>().IsValid);
    }

    [Fact]
    public void NamedCollationsAreQuotedOnColumnsAndIndexSlots()
    {
        const string name = "Text \"order\"";
        using ModelTestDatabase db = new(model => model.Entity<CollationCopy>()
            .HasCollation(r => r.Original, name)
            .Index(r => r.Copy, name: "IX_Copy", collationName: name)
            .Index(r => new { r.Original, r.Copy }, name: "IX_Pair",
                collations: [SQLiteCollation.Binary, SQLiteCollation.Inherit],
                collationNames: [null, name]));
        db.OpenConnection();
        Assert.Equal(raw.SQLITE_OK, raw.sqlite3_create_collation(db.Handle!, name, null,
            static (_, left, right) => string.CompareOrdinal(left, right)));
        db.Schema.CreateTable<CollationCopy>();

        Assert.Equal("CREATE TABLE \"CollationCopy\" (\"Id\" INTEGER PRIMARY KEY, \"Original\" TEXT COLLATE \"Text \"\"order\"\"\" NULL, \"Copy\" TEXT COLLATE NOCASE NULL)",
            db.ExecuteScalar<string>("SELECT sql FROM sqlite_master WHERE name = 'CollationCopy'"));
        Assert.Equal("CREATE INDEX \"IX_Copy\" ON \"CollationCopy\" (\"Copy\" COLLATE \"Text \"\"order\"\"\")",
            db.ExecuteScalar<string>("SELECT sql FROM sqlite_master WHERE name = 'IX_Copy'"));
        Assert.Equal("CREATE INDEX \"IX_Pair\" ON \"CollationCopy\" (\"Original\" COLLATE BINARY, \"Copy\" COLLATE \"Text \"\"order\"\"\")",
            db.ExecuteScalar<string>("SELECT sql FROM sqlite_master WHERE name = 'IX_Pair'"));
        Assert.True(db.Schema.ValidateModel<CollationCopy>().IsValid);
    }

    [Fact]
    public void UniqueIndexInheritsTheColumnAndAcceptsTheOriginalPositionalArguments()
    {
        using ModelTestDatabase db = new(model => model.Entity<CollationLabel>()
            .HasCollation(r => r.Text, SQLiteCollation.NoCase)
            .Index(r => r.Text, "IX_Label", true, null, SQLiteCollation.Inherit, null, SQLiteIndexDirection.Ascending, null));
        db.Schema.CreateTable<CollationLabel>();
        db.Table<CollationLabel>().Add(new CollationLabel { Id = 1, Text = "Example" });

        Assert.Equal("CREATE UNIQUE INDEX \"IX_Label\" ON \"CollationLabel\" (\"Text\" ASC)",
            db.ExecuteScalar<string>("SELECT sql FROM sqlite_master WHERE name = 'IX_Label'"));
        Assert.Throws<SQLiteException>(() => db.Table<CollationLabel>().Add(new CollationLabel { Id = 2, Text = "EXAMPLE" }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CreateAndAddColumnApplyDefaultsToOrdinaryAndComputedColumns(bool add)
    {
        using ModelTestDatabase db = new(model => model.Entity<CollationCopy>().Computed(r => r.Copy, r => r.Original));
        if (add)
        {
            db.Execute("CREATE TABLE \"CollationCopy\" (\"Id\" INTEGER PRIMARY KEY)");
            db.Schema.AddColumn<CollationCopy>(r => r.Original);
            db.Schema.AddColumn<CollationCopy>(r => r.Copy);
        }
        else
        {
            db.Schema.CreateTable<CollationCopy>();
        }

        Assert.Equal("CREATE TABLE \"CollationCopy\" (\"Id\" INTEGER PRIMARY KEY, \"Original\" TEXT COLLATE RTRIM NULL, \"Copy\" TEXT COLLATE NOCASE GENERATED ALWAYS AS (\"Original\") VIRTUAL)",
            db.ExecuteScalar<string>("SELECT sql FROM sqlite_master WHERE name = 'CollationCopy'"));
        Assert.True(db.Schema.ValidateModel<CollationCopy>().IsValid);
        List<CollationCopy> rows = [new() { Id = 1, Original = "a " }, new() { Id = 2, Original = "A" }];
        db.Table<CollationCopy>().AddRange(rows);
        Assert.Equal(rows.Where(r => r.Original!.TrimEnd(' ') == "a").Select(r => r.Id),
            db.Table<CollationCopy>().Where(r => r.Original == "a").Select(r => r.Id).ToList());
        Assert.Equal(rows.Where(r => StringComparer.OrdinalIgnoreCase.Equals(r.Original, "a")).Select(r => r.Id),
            db.Table<CollationCopy>().Where(r => r.Copy == "a").Select(r => r.Id).ToList());
    }

    [Fact]
    public void IndexRejectsConflictingCollationsAndWrongSlotCounts()
    {
        using ModelTestDatabase conflict = new(model => model.Entity<CollationLabel>()
            .Index(r => r.Text, collation: SQLiteCollation.Binary, collationName: "NOCASE"));
        Assert.Throws<ArgumentException>(() => conflict.Schema.CreateTable<CollationLabel>());

        using ModelTestDatabase count = new(model => model.Entity<CollationCopy>()
            .Index(r => new { r.Original, r.Copy }, collationNames: ["NOCASE"]));
        Assert.Throws<ArgumentException>(() => count.Schema.CreateTable<CollationCopy>());
    }

    [Fact]
    public void VirtualTableRejectsColumnCollation()
    {
        using ModelTestDatabase db = new(model => model.Entity<H25nFtsFluentDoc>()
            .HasCollation(r => r.Title, SQLiteCollation.NoCase));
        Assert.Throws<InvalidOperationException>(() => db.Schema.CreateTable<H25nFtsFluentDoc>());
    }

    private static int CompareNames(string? left, string? right)
    {
        return CultureInfo.InvariantCulture.CompareInfo.Compare(left, right,
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);
    }
}
