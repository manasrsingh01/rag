using LocalRag.Application;
using LocalRag.Infrastructure;
using Xunit;

namespace LocalRag.Tests;

public sealed class ParserContractTests : IDisposable
{
    private const string Job = "3f2b8c1e-5a7d-4e90-8b16-2c9d4f6a7e01", Sha = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";
    private static readonly string Sample = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "contract-samples/parsed-document.example.json"));
    private readonly string _path = Path.GetTempFileName();
    private Task<ParsedDocument> Read(string json, long limit = 1_000_000)
    {
        File.WriteAllText(_path, json);
        return ContainerParser.ReadAsync(_path, Job, Sha, limit, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Reads_the_shared_sample()
    {
        var parsed = await Read(Sample);
        Assert.Equal("partial", parsed.Status);
        Assert.Equal(3, parsed.Blocks.Count);
        Assert.Equal("Laptop", parsed.Blocks[1].Table!.Cells[2].Text);
        Assert.Equal(1, parsed.Blocks[0].Location.Page);
    }

    [Theory]
    [InlineData("\"page_parse_failed\"", "\"Bad Code!\"")]
    [InlineData("\"type\": \"table\"", "\"type\": \"script\"")]
    [InlineData("\"schemaVersion\": \"1.0\"", "\"schemaVersion\": \"9.9\"")]
    [InlineData("\"warnings\": []", "\"warnings\": [], \"extra\": 1")]
    [InlineData("\"status\": \"partial\"", "\"status\": ")]
    public async Task Rejects_output_that_breaks_the_contract(string from, string to)
    {
        Assert.Contains(from, Sample);
        Assert.Equal("parser_output_invalid", (await Assert.ThrowsAsync<RagException>(() => Read(Sample.Replace(from, to)))).Code);
    }

    [Fact]
    public async Task Rejects_output_for_another_job() =>
        Assert.Equal("parser_output_mismatch", (await Assert.ThrowsAsync<RagException>(() => Read(Sample.Replace("3f2b8c1e", "00000000")))).Code);

    [Fact]
    public async Task Rejects_oversized_output() =>
        Assert.Equal("parser_output_too_large", (await Assert.ThrowsAsync<RagException>(() => Read(Sample, 100))).Code);

    [Fact]
    public async Task Rejects_a_link_to_another_file()
    {
        var real = _path + ".real";
        File.WriteAllText(real, Sample);
        File.Delete(_path);
        File.CreateSymbolicLink(_path, real);
        try { Assert.Equal("parser_output_invalid", (await Assert.ThrowsAsync<RagException>(() => ContainerParser.ReadAsync(_path, Job, Sha, 1_000_000, TestContext.Current.CancellationToken))).Code); }
        finally { File.Delete(real); }
    }

    public void Dispose() => File.Delete(_path);
}
