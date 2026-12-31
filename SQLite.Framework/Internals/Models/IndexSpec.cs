namespace SQLite.Framework.Internals.Models;

internal sealed class IndexSpec
{
    public IndexSpec(string[] columns, bool[] expressions, string?[] collationNames, SQLiteIndexDirection[] directions, string name, bool unique, string? filterSql)
    {
        Columns = columns;
        Expressions = expressions;
        CollationNames = collationNames;
        Directions = directions;
        Name = name;
        Unique = unique;
        FilterSql = filterSql;
    }

    public string[] Columns { get; }
    public bool[] Expressions { get; }
    public string?[] CollationNames { get; }
    public SQLiteIndexDirection[] Directions { get; }
    public string Name { get; }
    public bool Unique { get; }
    public string? FilterSql { get; set; }
}
