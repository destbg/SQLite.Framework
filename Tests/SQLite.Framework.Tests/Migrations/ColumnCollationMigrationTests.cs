using SQLite.Framework.Enums;
using SQLite.Framework.Tests.Helpers;
using SQLitePCL;

namespace SQLite.Framework.Tests;

public class ColumnCollationMigrationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChangingOnlyTheColumnCollationKeepsRowsAndRebuildsInheritedIndexes(bool rebuild)
    {
        using ModelTestDatabase db = new(model => model.Entity<CollationLabel>()
            .HasCollation(r => r.Text, "CaseFold")
            .Index(r => r.Text, name: "IX_CaseFold"));
        db.OpenConnection();
        Assert.Equal(raw.SQLITE_OK, raw.sqlite3_create_collation(db.Handle!, "CaseFold", null,
            static (_, left, right) => StringComparer.OrdinalIgnoreCase.Compare(left, right)));
        db.Execute("CREATE TABLE \"CollationLabel\" (\"Id\" INTEGER PRIMARY KEY, \"Text\" TEXT NOT NULL)");
        db.Execute("CREATE INDEX \"IX_CaseFold\" ON \"CollationLabel\" (\"Text\")");
        List<CollationLabel> rows = [new() { Id = 1, Text = "A" }, new() { Id = 2, Text = "a" }, new() { Id = 3, Text = "" }];
        db.Table<CollationLabel>().AddRange(rows);
        Assert.Equal("Column 'CollationLabel'.'Text' has collation 'BINARY' but the model expects 'CaseFold'.",
            Assert.Single(db.Schema.ValidateModel<CollationLabel>().Issues));

        db.Schema.Migrations().Version(1, step => step.TableChanged<CollationLabel>(rebuild: rebuild)).Migrate();

        Assert.Equal("CREATE TABLE \"CollationLabel\" (\"Id\" INTEGER PRIMARY KEY, \"Text\" TEXT COLLATE \"CaseFold\" NOT NULL)",
            db.ExecuteScalar<string>("SELECT sql FROM sqlite_master WHERE name = 'CollationLabel'"));
        Assert.Equal("CaseFold", db.ExecuteScalar<string>("SELECT coll FROM pragma_index_xinfo('IX_CaseFold') WHERE seqno = 0"));
        Assert.True(db.Schema.ValidateModel<CollationLabel>().IsValid);
        Assert.Equal(rows.OrderBy(r => r.Id).Select(r => r.Text),
            db.Table<CollationLabel>().OrderBy(r => r.Id).Select(r => r.Text).ToList());
        Assert.Equal(rows.Where(r => StringComparer.OrdinalIgnoreCase.Equals(r.Text, "a")).OrderBy(r => r.Id).Select(r => r.Id),
            db.Table<CollationLabel>().Where(r => r.Text == "a").OrderBy(r => r.Id).Select(r => r.Id).ToList());
        Assert.Equal(0, db.Schema.MigrateByRebuild<CollationLabel>());
    }

    [Fact]
    public void RemovingACollationRestoresBinaryComparison()
    {
        using TestDatabase db = new();
        db.Execute("CREATE TABLE \"CollationLabel\" (\"Id\" INTEGER PRIMARY KEY, \"Text\" TEXT COLLATE NOCASE NOT NULL)");
        Assert.Equal("Column 'CollationLabel'.'Text' has collation 'NOCASE' but the model expects 'BINARY'.",
            Assert.Single(db.Schema.ValidateModel<CollationLabel>().Issues));
        db.Schema.MigrateByRebuild<CollationLabel>();
        Assert.Equal("CREATE TABLE \"CollationLabel\" (\"Id\" INTEGER PRIMARY KEY, \"Text\" TEXT NOT NULL)",
            db.ExecuteScalar<string>("SELECT sql FROM sqlite_master WHERE name = 'CollationLabel'"));
        Assert.True(db.Schema.ValidateModel<CollationLabel>().IsValid);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UpdatesUseTheNewColumnCollationBeforeADeferredRebuild(bool expressionDefault)
    {
        using ModelTestDatabase db = new(model =>
        {
            var entity = model.Entity<CollationCopy>().IsRequired(r => r.Original);
            if (expressionDefault)
            {
                entity.Default(r => r.Copy, () => SQLiteFunctions.Printf("%s", "seed"));
            }
            else
            {
                entity.Default(r => r.Copy, "seed");
            }
        });
        db.Execute("CREATE TABLE CollationCopy (Id INTEGER PRIMARY KEY, Original TEXT COLLATE RTRIM)");
        db.Execute("INSERT INTO CollationCopy VALUES (1, NULL), (2, 'kept')");

        db.Schema.Migrations()
            .Version(1, step => step.Update<CollationCopy>(r => r.Copy == "SEED", s => s.Set(r => r.Copy, "updated")))
            .Version(2, step => step.TableChanged<CollationCopy>(s => s.Set(r => r.Original, r => r.Original ?? "filled")))
            .Migrate();

        List<CollationCopy> rows = db.Table<CollationCopy>().OrderBy(r => r.Id).ToList();
        Assert.Equal(["filled", "kept"], rows.Select(r => r.Original));
        Assert.Equal(["updated", "updated"], rows.Select(r => r.Copy));
        Assert.True(db.Schema.ValidateModel<CollationCopy>().IsValid);
    }
}
