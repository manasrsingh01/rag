using System.Globalization;
using DuckDB.NET.Data;
using LocalRag.Application;

namespace LocalRag.Infrastructure;

/// <summary>
/// Each question gets its own empty database in memory, filled with a copy of the tables. Before the query runs, the database loses
/// access to files, the network, and extensions, and its settings are locked. So a query written by the model can only read the copy.
/// </summary>
public sealed class DuckDbTables : ITableDatabase
{
    private const int MaxRows = 50, MaxText = 6000;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    public async Task<QueryResult> QueryAsync(IReadOnlyList<DataTable> tables, string sql, CancellationToken ct)
    {
        // DuckDB works on the calling thread, so it gets one of its own.
        return await Task.Run(() => Query(tables, sql, ct), ct);
    }

    private static QueryResult Query(IReadOnlyList<DataTable> tables, string sql, CancellationToken ct)
    {
        using var connection = new DuckDBConnection("DataSource=:memory:");
        connection.Open();
        foreach (var setting in new[] { "SET autoinstall_known_extensions=false", "SET autoload_known_extensions=false", "SET allow_community_extensions=false",
            "SET memory_limit='1GB'", "SET threads=4", "SET max_temp_directory_size='0B'", "SET enable_external_access=false" }) Run(connection, setting);
        foreach (var table in tables) Load(connection, table);
        Run(connection, "SET lock_configuration=true");

        try
        {
            // Only SELECT can be turned into this form, so anything else is refused before it runs.
            using (var check = connection.CreateCommand())
            {
                check.CommandText = "SELECT json_serialize_sql(CAST($1 AS VARCHAR))";
                check.Parameters.Add(new DuckDBParameter(sql));
                using var form = System.Text.Json.JsonDocument.Parse((string)check.ExecuteScalar()!);
                if (form.RootElement.GetProperty("error").GetBoolean()) throw new QueryException(form.RootElement.TryGetProperty("error_message", out var why) ? why.GetString()! : "Only one SELECT is allowed.");
                if (form.RootElement.GetProperty("statements").GetArrayLength() != 1) throw new QueryException("Only one SELECT is allowed.");
            }
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Limit);
            using var stop = limit.Token.Register(command.Cancel);
            using var reader = command.ExecuteReader();
            var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToList();
            var rows = new List<string[]>();
            var length = 0;
            while (reader.Read())
            {
                if (rows.Count == MaxRows || length > MaxText) return new(columns, rows, true);
                var row = Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? "" : Show(reader.GetValue(i))).ToArray();
                length += row.Sum(v => v.Length);
                rows.Add(row);
            }
            return new(columns, rows, false);
        }
        catch (Exception e) when (e is DuckDBException or OperationCanceledException or InvalidOperationException)
        {
            ct.ThrowIfCancellationRequested();
            var message = e is DuckDBException ? e.Message : "The query took too long.";
            throw new QueryException(message.Length > 600 ? message[..600] : message);
        }
    }

    private static void Load(DuckDBConnection connection, DataTable table)
    {
        // Names were cleaned to letters, digits, and underscores. Quoting them avoids clashes with SQL words.
        Run(connection, $"CREATE TABLE \"{table.Name}\" ({string.Join(", ", table.Columns.Select(c => $"\"{c.Name}\" {Type(c)}"))})");
        using var appender = connection.CreateAppender(table.Name);
        foreach (var values in table.Rows)
        {
            var row = appender.CreateRow();
            for (var c = 0; c < table.Columns.Count; c++)
            {
                if (values[c] is not { } value) { row.AppendNullValue(); continue; }
                _ = table.Columns[c].Kind switch
                {
                    ColumnKind.Whole => row.AppendValue(long.Parse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)),
                    ColumnKind.Decimal => row.AppendValue(decimal.Parse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture)),
                    ColumnKind.Date => row.AppendValue(DateOnly.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture)),
                    ColumnKind.Time => row.AppendValue(DateTime.Parse(value, CultureInfo.InvariantCulture)),
                    _ => row.AppendValue(value),
                };
            }
            row.EndRow();
        }
    }

    private static string Type(DataColumn column) => column.Kind switch
    {
        ColumnKind.Whole => "BIGINT", ColumnKind.Decimal => $"DECIMAL(38,{column.Scale})", ColumnKind.Date => "DATE", ColumnKind.Time => "TIMESTAMP", _ => "VARCHAR",
    };

    private static string Show(object value)
    {
        var text = value switch
        {
            double d => Math.Round(d, 4).ToString("0.####", CultureInfo.InvariantCulture),
            float f => Math.Round(f, 4).ToString("0.####", CultureInfo.InvariantCulture),
            decimal m => m.ToString("0.##########", CultureInfo.InvariantCulture),
            DateOnly day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DateTime time => time.TimeOfDay == TimeSpan.Zero ? time.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            IFormattable other => other.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "",
        };
        return text.Length > 300 ? text[..300] + "…" : text.ReplaceLineEndings(" ");
    }

    private static void Run(DuckDBConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
