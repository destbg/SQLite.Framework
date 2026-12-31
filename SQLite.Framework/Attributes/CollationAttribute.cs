namespace SQLite.Framework.Attributes;

/// <summary>
/// Sets the default collation for a column and its indexes.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class CollationAttribute : Attribute
{
    /// <summary>
    /// Uses a built-in SQLite collation.
    /// </summary>
    public CollationAttribute(SQLiteCollation collation)
    {
        Name = CollationSql.GetName(collation);
    }

    /// <summary>
    /// Uses the named collation. Register custom collations on each connection.
    /// </summary>
    public CollationAttribute(string name)
    {
        Name = CollationSql.ValidateName(name);
    }

    /// <summary>
    /// The collation name or null to leave the column default unset.
    /// </summary>
    public string? Name { get; }
}
