namespace SQLite.Framework.Internals.Helpers;

/// <summary>
/// Builds the schema SQL for a table from its <see cref="TableMapping" />. One generator is shared
/// by <c>CreateTable</c> and <c>Migrate</c> so every path produces the same SQL and drift detection
/// stays exact. All schema configuration is read from the mapping, which is the single source of
/// truth.
/// </summary>
internal static class SchemaSqlBuilder
{
    public static string BuildCreateTable(SQLiteDatabase database, TableMapping mapping, string tableName, bool ifNotExists)
    {
        TableColumn[] primaryKeyColumns = mapping.Columns.Where(c => c.IsPrimaryKey).OrderBy(c => c.PrimaryKeyOrder).ToArray();
        bool hasCompositePrimaryKey = primaryKeyColumns.Length > 1;

        if (hasCompositePrimaryKey)
        {
            TableColumn? autoIncrementKey = primaryKeyColumns.FirstOrDefault(c => c.IsAutoIncrement);
            if (autoIncrementKey != null)
            {
                throw new InvalidOperationException(
                    $"Column '{autoIncrementKey.Name}' on table '{tableName}' is part of a composite primary key and is also marked auto-increment. " +
                    "SQLite only allows auto-increment on a single-column INTEGER PRIMARY KEY.");
            }
        }
        else
        {
            TableColumn? autoIncrementKey = primaryKeyColumns.FirstOrDefault(c => c.IsAutoIncrement);
            if (autoIncrementKey != null && autoIncrementKey.ColumnType != SQLiteColumnType.Integer)
            {
                throw new InvalidOperationException(
                    $"Column '{autoIncrementKey.Name}' on table '{tableName}' is marked auto-increment but stores type '{autoIncrementKey.ColumnType}'. " +
                    "SQLite only allows auto-increment on a single-column INTEGER PRIMARY KEY.");
            }
        }

        TableColumn? nonKeyAutoIncrement = mapping.Columns.FirstOrDefault(c => c.IsAutoIncrement && !c.IsPrimaryKey);
        if (nonKeyAutoIncrement != null)
        {
            throw new InvalidOperationException(
                $"Column '{nonKeyAutoIncrement.Name}' on table '{tableName}' is marked auto-increment but is not the primary key. " +
                "SQLite only allows auto-increment on a single-column INTEGER PRIMARY KEY.");
        }

        if (mapping.WithoutRowId)
        {
            TableColumn? autoIncrementKey = primaryKeyColumns.FirstOrDefault(c => c.IsAutoIncrement);
            if (autoIncrementKey != null)
            {
                throw new InvalidOperationException(
                    $"Column '{autoIncrementKey.Name}' on table '{tableName}' is marked auto-increment on a WITHOUT ROWID table. " +
                    "SQLite does not allow auto-increment on WITHOUT ROWID tables.");
            }
        }

        StringBuilder sb = new();
        sb.Append("CREATE TABLE ");
        if (ifNotExists)
        {
            sb.Append("IF NOT EXISTS ");
        }
        sb.Append('"');
        sb.Append(tableName);
        sb.Append("\" (");

        bool first = true;
        foreach (TableColumn col in mapping.Columns)
        {
            if (!first) sb.Append(", ");
            first = false;

            ComputedColumnSpec? cc = mapping.ComputedColumns.FirstOrDefault(c => c.Column.Name == col.Name);
            if (cc != null)
            {
                sb.Append(IdentifierGuard.Quote(col.Name));
                sb.Append(' ');
                sb.Append(col.ColumnType.ToString().ToUpperInvariant());
                sb.Append(CollationSql.Clause(col.CollationName));
                sb.Append(" GENERATED ALWAYS AS (");
                sb.Append(cc.ExpressionSql);
                sb.Append(") ");
                sb.Append(cc.Stored ? "STORED" : "VIRTUAL");
            }
            else
            {
                sb.Append(CommonHelpers.GetCreateColumnSql(col, !hasCompositePrimaryKey));
            }
        }

        foreach (ShadowColumnSpec shadow in mapping.ShadowColumns)
        {
            sb.Append(", ");
            sb.Append(shadow.ToColumnSql());
        }

        if (hasCompositePrimaryKey)
        {
            sb.Append(", PRIMARY KEY (");
            for (int i = 0; i < primaryKeyColumns.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('"');
                sb.Append(primaryKeyColumns[i].Name);
                sb.Append('"');
            }
            sb.Append(')');
        }

        foreach (CheckConstraintSpec check in mapping.Checks)
        {
            sb.Append(", ");
            if (!string.IsNullOrEmpty(check.Name))
            {
                sb.Append("CONSTRAINT \"");
                sb.Append(check.Name.Replace("\"", "\"\""));
                sb.Append("\" ");
            }
            sb.Append("CHECK (");
            sb.Append(check.Sql);
            sb.Append(')');
        }

        foreach (ForeignKeyInfo composite in mapping.CompositeForeignKeys)
        {
            sb.Append(", ");
            ForeignKeySql.WriteSql(composite, sb, inline: false);
        }

        sb.Append(')');

        if (mapping.WithoutRowId)
        {
            sb.Append(" WITHOUT ROWID");
        }

        if (mapping.Strict)
        {
#if SQLITE_FRAMEWORK_VERSION_AWARE
            database.Options.EnsureMinimumVersion(SQLiteMinimumVersion.V3_37, "STRICT tables");
#endif
            sb.Append(mapping.WithoutRowId ? ", STRICT" : " STRICT");
        }

        return sb.ToString();
    }

    public static List<(string Name, string Sql)> BuildIndexes(TableMapping mapping, string tableName, bool ifNotExists)
    {
        string existsClause = ifNotExists ? "IF NOT EXISTS " : string.Empty;
        List<string> names = [];
        Dictionary<string, (List<(string Key, string Sql)> Fragments, bool Unique, string? Where)> merged =
            new(StringComparer.OrdinalIgnoreCase);

        void Add(string name, IEnumerable<(string Key, string Sql)> fragments, bool unique, string? where)
        {
            if (!merged.TryGetValue(name, out (List<(string Key, string Sql)> Fragments, bool Unique, string? Where) entry))
            {
                entry = ([], false, null);
                names.Add(name);
            }

            foreach ((string key, string sql) in fragments)
            {
                int existing = entry.Fragments.FindIndex(f => string.Equals(f.Key, key, StringComparison.OrdinalIgnoreCase));
                if (existing < 0)
                {
                    entry.Fragments.Add((key, sql));
                }
                else if (sql.Length > entry.Fragments[existing].Sql.Length)
                {
                    entry.Fragments[existing] = (key, sql);
                }
            }

            merged[name] = (entry.Fragments, entry.Unique || unique, entry.Where ?? where);
        }

        var indexGroups = mapping.Columns
            .SelectMany(col => col.Indices.Select(idx => (
                Name: idx.Name ?? ("idx_" + tableName + "_" + col.Name),
                Column: col.Name,
                Order: idx.Order,
                IsUnique: idx.IsUnique,
                Collation: CollationSql.GetName(idx.Collation, idx.CollationName),
                Direction: idx.Direction)))
            .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var group in indexGroups)
        {
            var ordered = group.OrderBy(x => x.Order).ToArray();
            Add(group.Key,
                ordered.Select(x => (x.Column,
                    IdentifierGuard.Quote(x.Column) + CollationSql.Clause(x.Collation) + CommonHelpers.Clause(x.Direction))),
                group.Any(x => x.IsUnique),
                where: null);
        }

        foreach (IndexSpec index in mapping.Indexes)
        {
            Add(index.Name,
                index.Columns.Select((c, i) => (c,
                    (index.Expressions[i] ? c : IdentifierGuard.Quote(c)) + CollationSql.Clause(index.CollationNames[i]) + CommonHelpers.Clause(index.Directions[i]))),
                index.Unique,
                index.FilterSql);
        }

        List<(string, string)> statements = [];
        foreach (string name in names)
        {
            (List<(string Key, string Sql)> fragments, bool unique, string? filterSql) = merged[name];
            string uniqueClause = unique ? "UNIQUE " : string.Empty;
            string columnList = string.Join(", ", fragments.Select(f => f.Sql));
            string where = filterSql == null ? string.Empty : $" WHERE {filterSql}";
            statements.Add((name, $"CREATE {uniqueClause}INDEX {existsClause}\"{name.Replace("\"", "\"\"")}\" ON \"{tableName}\" ({columnList}){where}"));
        }

        return statements;
    }

    public static List<(string Name, string Sql)> BuildTriggers(TableMapping mapping, string tableName, bool ifNotExists)
    {
        List<(string, string)> statements = [];
        foreach (TriggerSpec trigger in mapping.Triggers)
        {
            statements.Add((trigger.Name, BuildCreateTrigger(tableName, trigger.Name, trigger.Timing, trigger.Event, trigger.WhenSql, trigger.BodySql, ifNotExists)));
        }

        return statements;
    }

    public static string BuildCreateTrigger(string tableName, string name, SQLiteTriggerTiming timing, SQLiteTriggerEvent @event, string? when, string body, bool ifNotExists)
    {
        StringBuilder sb = new();
        sb.Append("CREATE TRIGGER ");
        if (ifNotExists)
        {
            sb.Append("IF NOT EXISTS ");
        }
        sb.Append('"');
        sb.Append(name.Replace("\"", "\"\""));
        sb.Append("\" ");
        sb.Append(timing switch
        {
            SQLiteTriggerTiming.Before => "BEFORE",
            SQLiteTriggerTiming.After => "AFTER",
            SQLiteTriggerTiming.InsteadOf => "INSTEAD OF",
            _ => throw new ArgumentOutOfRangeException(nameof(timing)),
        });
        sb.Append(' ');
        sb.Append(@event switch
        {
            SQLiteTriggerEvent.Insert => "INSERT",
            SQLiteTriggerEvent.Update => "UPDATE",
            SQLiteTriggerEvent.Delete => "DELETE",
            _ => throw new ArgumentOutOfRangeException(nameof(@event)),
        });
        sb.Append(" ON \"");
        sb.Append(tableName);
        sb.Append('"');
        sb.Append(" FOR EACH ROW");
        if (!string.IsNullOrEmpty(when))
        {
            sb.Append(" WHEN ");
            sb.Append(when);
        }
        sb.Append(" BEGIN ");
        sb.Append(body);
        if (!body.TrimEnd().EndsWith(';'))
        {
            sb.Append(';');
        }
        sb.Append(" END");

        return sb.ToString();
    }
}
