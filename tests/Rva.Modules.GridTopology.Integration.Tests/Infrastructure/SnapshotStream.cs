using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Rva.Modules.GridTopology.Integration.Tests.Infrastructure;

/// <summary>
/// The topology snapshot endpoint (p1-s01g), <c>GET /api/topology/snapshot</c>, as a client sees it: NDJSON lines, each
/// with a <c>record</c> member (<c>snapshot</c>, then <c>node</c> lines, then <c>asset</c> lines, then <c>end</c>).
/// </summary>
internal static class SnapshotStream
{
    public const string Path = "/api/topology/snapshot";
    public const string ContentType = "application/x-ndjson";

    public static string Url(string level, string code, string detail, DateTimeOffset? asOf = null) =>
        $"{Path}?level={Uri.EscapeDataString(level)}&code={Uri.EscapeDataString(code)}&detail={Uri.EscapeDataString(detail)}"
        + (asOf is { } at ? "&asOf=" + Uri.EscapeDataString(at.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)) : "");

    /// <summary>The whole response body as bytes, after checking it is a 200 NDJSON response.</summary>
    public static async Task<byte[]> GetBytesAsync(HttpClient client, string url, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync(url, cancellationToken);
        var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: {(int)response.StatusCode} {Encoding.UTF8.GetString(body)}");
        Assert.Equal(ContentType, response.Content.Headers.ContentType?.MediaType);
        return body;
    }

    /// <summary>A complete response, parsed and checked for the order of its records.</summary>
    public static async Task<SnapshotLines> GetAsync(HttpClient client, string url, CancellationToken cancellationToken)
    {
        var lines = SnapshotLines.Parse(await GetBytesAsync(client, url, cancellationToken));
        lines.AssertComplete();
        return lines;
    }

    /// <summary>The record kind of a line: snapshot, node, asset, or end.</summary>
    public static string Record(JsonElement line) => line.GetProperty("record").GetString()!;

    /// <summary>
    /// Reads lines until the stream ends or the read fails (a response the server aborted), so a test can look at what
    /// arrived. Returns the lines and the exception that ended the read, if any.
    /// </summary>
    public static async Task<(List<string> Lines, Exception? Failure)> ReadRestAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var lines = new List<string>();
        try
        {
            while (await reader.ReadLineAsync(cancellationToken) is { } line)
                lines.Add(line);
            return (lines, null);
        }
        catch (Exception e) when (e is IOException or HttpRequestException)
        {
            return (lines, e);
        }
    }
}

/// <summary>A snapshot response split into its records.</summary>
internal sealed class SnapshotLines
{
    private SnapshotLines(IReadOnlyList<JsonElement> records) => Records = records;

    public IReadOnlyList<JsonElement> Records { get; }

    public JsonElement Header => Records[0];

    public IReadOnlyList<JsonElement> Nodes => Records.Where(r => SnapshotStream.Record(r) == "node").ToList();

    public IReadOnlyList<JsonElement> Assets => Records.Where(r => SnapshotStream.Record(r) == "asset").ToList();

    public JsonElement End => Records[^1];

    public static SnapshotLines Parse(byte[] body)
    {
        var text = Encoding.UTF8.GetString(body);
        Assert.EndsWith("\n", text, StringComparison.Ordinal);
        var records = text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonDocument.Parse(line).RootElement.Clone())
            .ToList();
        Assert.NotEmpty(records);
        return new SnapshotLines(records);
    }

    /// <summary>
    /// The order the endpoint promises: the snapshot header first, then every node (the root first, each node after its
    /// parent when the parent is in the scope), then every asset, then the end marker with the counts.
    /// </summary>
    public void AssertComplete()
    {
        var kinds = Records.Select(SnapshotStream.Record).ToList();
        Assert.Equal("snapshot", kinds[0]);
        Assert.Equal("end", kinds[^1]);
        Assert.Equal(1, kinds.Count(k => k == "snapshot"));
        Assert.Equal(1, kinds.Count(k => k == "end"));
        var middle = kinds.Skip(1).SkipLast(1).ToList();
        Assert.All(middle, k => Assert.Contains(k, new[] { "node", "asset" }));
        var firstAsset = middle.IndexOf("asset");
        if (firstAsset >= 0)
            Assert.DoesNotContain("node", middle.Skip(firstAsset));

        var nodes = Nodes;
        Assert.NotEmpty(nodes);
        Assert.Equal(Header.GetProperty("root").GetProperty("gridNodeId").GetInt64(), nodes[0].GetProperty("gridNodeId").GetInt64());
        var seen = new HashSet<long>();
        var inScope = nodes.Select(n => n.GetProperty("gridNodeId").GetInt64()).ToHashSet();
        foreach (var node in nodes)
        {
            if (node.GetProperty("parent") is { ValueKind: JsonValueKind.Object } parent && inScope.Contains(parent.GetProperty("gridNodeId").GetInt64()))
                Assert.Contains(parent.GetProperty("gridNodeId").GetInt64(), seen);
            Assert.True(seen.Add(node.GetProperty("gridNodeId").GetInt64()), "a node appears twice");
        }

        Assert.Equal(nodes.Count, End.GetProperty("nodeCount").GetInt32());
        Assert.Equal(Assets.Count, End.GetProperty("assetCount").GetInt32());
    }

    public JsonElement Node(string level, string code) =>
        Nodes.Single(n => n.GetProperty("level").GetString() == level && n.GetProperty("code").GetString() == code);

    public JsonElement Asset(string code) => Assets.Single(a => a.GetProperty("code").GetString() == code);
}
