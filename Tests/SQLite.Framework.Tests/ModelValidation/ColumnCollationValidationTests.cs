using SQLite.Framework.Enums;
using SQLite.Framework.Tests.Helpers;

namespace SQLite.Framework.Tests;

public class CollationLabelView
{
    public string? Text { get; set; }
}

public class ColumnCollationValidationTests
{
    [Fact]
    public void BuiltInNamesIgnoreCaseAndComputedColumnsReportDrift()
    {
        using ModelTestDatabase db = new(model => model.Entity<CollationCopy>()
            .Computed(r => r.Copy, r => r.Original));
        db.Execute("CREATE TABLE CollationCopy (Id INTEGER PRIMARY KEY, Original TEXT COLLATE rtrim, Copy TEXT COLLATE BINARY GENERATED ALWAYS AS (Original) VIRTUAL)");

        Assert.Equal("Column 'CollationCopy'.'Copy' has collation 'BINARY' but the model expects 'NOCASE'.",
            Assert.Single(db.Schema.ValidateModel<CollationCopy>().Issues));
    }

    [Fact]
    public void ViewColumnsHaveNoDeclaredCollationMetadata()
    {
        using ModelTestDatabase db = new(model => model.Entity<CollationLabelView>()
            .HasCollation(r => r.Text, SQLiteCollation.NoCase));
        db.Execute("CREATE TABLE LabelSource (Text TEXT COLLATE NOCASE)");
        db.Execute("CREATE VIEW CollationLabelView AS SELECT Text FROM LabelSource");

        Assert.Empty(db.Schema.ValidateModel<CollationLabelView>().Issues);
    }
}
