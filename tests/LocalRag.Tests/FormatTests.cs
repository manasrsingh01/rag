using System.Text;
using LocalRag.Application;
using LocalRag.Infrastructure;
using Xunit;

namespace LocalRag.Tests;

public sealed class FormatTests
{
    private static IReadOnlyList<ParsedBlock> Read(string text, string type) => TextParser.Read(Encoding.UTF8.GetBytes(text), type);
    private static string Code(string text, string type) => Assert.Throws<RagException>(() => Read(text, type)).Code;

    [Fact]
    public void Text_keeps_its_paragraphs_and_lines()
    {
        Assert.Equal(["Notes", "line one\nline two"], Read("Notes\r\n\r\nline one\r\nline two\r\n", TextParser.Text).Select(b => b.Text));
        Assert.All(Read(string.Join('\n', Enumerable.Range(0, 500).Select(i => $"entry {i} of the log")), TextParser.Text), b => Assert.True(b.Text.Length <= 1200));
    }

    [Fact]
    public void Text_in_other_encodings_is_read()
    {
        Assert.Equal("Grüße", TextParser.Read(Encoding.Latin1.GetBytes("Grüße"), TextParser.Text)[0].Text);
        Assert.Equal("Grüße", TextParser.Read([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("Grüße")], TextParser.Text)[0].Text);
    }

    [Fact]
    public void Other_content_is_not_read_as_text()
    {
        Assert.Equal("type_mismatch", Code("%PDF-1.7 something", TextParser.Text));
        Assert.Equal("type_mismatch", Code("a\0b", TextParser.Code));
        Assert.Equal("empty_file", Code(" \n ", TextParser.Text));
    }

    [Fact]
    public void Json_becomes_lines_and_tables()
    {
        var blocks = Read("""{"line":{"name":"L12","speed":85},"steps":[{"code":"R1","minutes":20},{"code":"R2","minutes":25,"note":null}],"deep":{"a":{"b":{"c":true}}}}""", TextParser.Json);
        Assert.Equal("line.name: L12\nline.speed: 85", blocks[0].Text);
        var table = Assert.Single(blocks, b => b.Table is not null);
        Assert.Equal((0, "steps"), (table.HeadingPath.Count, table.Location.Sheet));
        Assert.Equal("code | minutes | note\nR1 | 20 | \nR2 | 25 |", table.Text);
        Assert.Equal("deep > a: b.c: true", $"{string.Join(" > ", blocks[^1].HeadingPath)}: {blocks[^1].Text}");
        Assert.Equal(3, Read("{\"a\":1}\n{\"a\":2}", TextParser.Json)[0].Table!.RowCount);
    }

    [Fact]
    public void Deep_or_broken_json_is_refused()
    {
        Assert.Equal("corrupt_file", Code(new string('[', 100_000) + new string(']', 100_000), TextParser.Json));
        Assert.Equal("corrupt_file", Code("{\"a\":", TextParser.Json));
    }

    [Fact]
    public void Xml_becomes_lines_and_tables()
    {
        var blocks = Read("""<?xml version="1.0"?><catalogue site="Esbjerg"><part id="QX-19"><name>Ball valve</name></part><part id="QX-20"><name>Check valve</name></part><note>Order <b>early</b> in May.</note></catalogue>""", TextParser.Xml);
        Assert.Contains(blocks, b => b.Text.StartsWith("site: Esbjerg"));
        Assert.Contains(blocks, b => b.Text == "id | name\nQX-19 | Ball valve\nQX-20 | Check valve");
        Assert.Contains(blocks, b => b.Text.EndsWith("note: Order early in May."));
    }

    [Theory]
    [InlineData("""<!DOCTYPE a [<!ENTITY x SYSTEM "file:///etc/passwd">]><a>&x;</a>""")]
    [InlineData("""<!DOCTYPE l [<!ENTITY a "lol"><!ENTITY b "&a;&a;&a;">]><l>&b;</l>""")]
    [InlineData("""<!DOCTYPE a SYSTEM "http://example.com/a.dtd"><a>x</a>""")]
    public void Xml_entities_and_external_files_are_refused(string xml) => Assert.Equal("corrupt_file", Code(xml, TextParser.Xml));

    [Fact]
    public void Deep_xml_is_refused() => Assert.Equal("corrupt_file", Code(string.Concat(Enumerable.Repeat("<a>", 50_000)) + string.Concat(Enumerable.Repeat("</a>", 50_000)), TextParser.Xml));

    [Fact]
    public void Code_is_split_at_classes_and_functions()
    {
        var blocks = Read("import os\n\nMAX = 7\n\nclass Pump:\n    def start(self):\n        pass\n\ndef main():\n    run()\n", TextParser.Code);
        Assert.Equal(["", "class Pump", "def main"], blocks.Select(b => string.Join(" ", b.HeadingPath)));
        Assert.Contains("    def start(self):", blocks[1].Text);
    }

    [Fact]
    public void Every_type_belongs_to_one_filter_group()
    {
        foreach (var type in FileKinds.MediaTypes.Values.Distinct()) Assert.Single(FileKinds.All, k => k.MediaTypes.Contains(type));
    }

    // Spreadsheet calculations

    private static DataTable Table(string csv)
    {
        var rows = csv.Split('\n').Select(l => l.Split(';')).ToArray();
        var cells = rows.SelectMany((r, i) => r.Select((t, c) => new ParsedCell(i, c, t, i == 0))).Where(c => c.Text.Length > 0).ToList();
        var parsed = new ParsedDocument("1.0", "", "", "", "succeeded", new("", null, null), [new(0, "table", "", [], null, new(null, null, "Orders"), new(rows.Length, rows[0].Length, cells))], [], []);
        return Assert.Single(DataTables.From(parsed, "orders.xlsx", Guid.Empty, []));
    }
    private static async Task<string> Query(string csv, string sql)
    {
        var result = await new DuckDbTables().QueryAsync([Table(csv)], sql, TestContext.Current.CancellationToken);
        return string.Join('\n', result.Rows.Select(r => string.Join('|', r)));
    }

    [Fact]
    public async Task Sums_are_exact_and_ignore_the_total_row()
    {
        const string csv = "Region;Größe (EUR);Day\nNorth;0.1;2026-01-01\nSouth;0.2;2026-02-01\nNorth;1200;2026-03-01\nTotal;1200.3;";
        Assert.Equal("1200.3", await Query(csv, "SELECT sum(grosse_eur) FROM orders".Replace("grosse", "gro_e")));
        Assert.Equal("North|1200.1\nSouth|0.2", await Query(csv, "SELECT region, sum(gro_e_eur) AS total FROM orders GROUP BY region ORDER BY region"));
        Assert.Equal("2", await Query(csv, "SELECT count(*) FROM orders WHERE day >= DATE '2026-02-01'"));
    }

    [Fact]
    public async Task Column_names_that_are_sql_words_can_be_used() =>
        Assert.Equal("PO-2", await Query("Order;Group\nPO-1;a\nPO-2;b", "SELECT order_field FROM orders WHERE group_field = 'b'"));

    [Theory]
    [InlineData("1,200.50", "99", ColumnKind.Decimal, "1200.50")]
    [InlineData("1.200,5", "99,25", ColumnKind.Decimal, "1200.5")]
    [InlineData("€ 1,200", "€ 50", ColumnKind.Whole, "1200")]
    [InlineData("00417", "00522", ColumnKind.Text, "00417")]
    [InlineData("12 bar", "14", ColumnKind.Text, "12 bar")]
    [InlineData("2026-01-31", "2026-02-01", ColumnKind.Date, "2026-01-31")]
    public void Values_get_the_right_type(string first, string second, ColumnKind kind, string stored)
    {
        var table = Table($"Name;Value\na;{first}\nb;{second}\nc;n/a");
        Assert.Equal((kind, stored), (table.Columns[1].Kind, table.Rows[0][1]));
        Assert.Null(table.Rows[2][1]);
    }

    [Theory]
    [InlineData("SELECT * FROM read_csv('/etc/passwd')")]
    [InlineData("SELECT * FROM read_text('/etc/hosts')")]
    [InlineData("SELECT * FROM '/etc/passwd'")]
    [InlineData("SELECT * FROM glob('/Users/*')")]
    [InlineData("SELECT * FROM read_csv('http://127.0.0.1:5210/')")]
    [InlineData("COPY orders TO '/tmp/localrag-stolen.csv'")]
    [InlineData("ATTACH '/tmp/localrag-other.db'")]
    [InlineData("INSTALL httpfs")]
    [InlineData("LOAD httpfs")]
    [InlineData("SET enable_external_access=true")]
    [InlineData("SELECT 1; SELECT 2")]
    [InlineData("SELECT 1; DROP TABLE orders")]
    [InlineData("DROP TABLE orders")]
    [InlineData("INSERT INTO orders VALUES ('x', 1)")]
    [InlineData("CREATE TABLE x AS SELECT 1")]
    [InlineData("PRAGMA database_list")]
    [InlineData("EXPORT DATABASE '/tmp/localrag-export'")]
    [InlineData("SELEC nonsense")]
    public async Task A_query_cannot_reach_anything_but_the_table(string sql) => await Assert.ThrowsAsync<QueryException>(() => Query("Name;Value\na;1\nb;2", sql));

    [Fact]
    public void Rows_of_a_calculated_sheet_are_left_out_but_other_passages_stay()
    {
        Guid book = Guid.NewGuid(), letter = Guid.NewGuid();
        Passage Of(string label, Guid document, string heading) => new(label, "t", "p", heading, null, null, heading, 1, 1) { DocumentId = document };
        var found = new[] { Of("S1", book, "Sheet Orders"), Of("S2", book, "Sheet Targets"), Of("S3", letter, "Sheet Orders") };
        var result = AskService.WithCalculation(new(Of("S4", book, "Calculation"), [(book, "Orders")]), found);
        Assert.Equal([("S1", "Calculation"), ("S2", "Sheet Targets"), ("S3", "Sheet Orders")], result.Select(p => (p.Label, p.HeadingPath)));
    }

    [Fact]
    public async Task A_query_that_never_ends_is_stopped()
    {
        var started = Environment.TickCount64;
        await Assert.ThrowsAsync<QueryException>(() => Query("Name;Value\na;1\nb;2", "SELECT count(*) FROM range(100000000) a, range(100000000) b WHERE a.range * b.range = 7"));
        Assert.True(Environment.TickCount64 - started < 20_000);
    }
}
