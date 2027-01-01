using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Rva.Modules.GridTopology.Features.GetTopologySnapshot;

/// <summary>
/// <c>GET /api/topology/snapshot?level=&amp;code=&amp;detail=&amp;asOf=</c>: the topology snapshot for <c>Rva.Simulator</c>,
/// streamed as it is read, so a large scope is never held in memory whole.
/// <para>
/// The arguments are checked, and the root resolved, before the first byte: a failure there is problem+json with a
/// module <c>code</c> (400 or 404), as on every endpoint. A success is <c>200</c>, <c>application/x-ndjson</c>: one JSON
/// object per line, each with a <c>record</c> member naming it, in this order:
/// </para>
/// <list type="number">
/// <item><c>snapshot</c>: <c>root</c> (<c>gridNodeId</c>, <c>level</c>, <c>code</c>), <c>detail</c>, <c>asOf</c> (the
/// version read, ISO 8601 in UTC).</item>
/// <item>One <c>node</c> per node, the root first and every node after its parent: <c>gridNodeId</c>, <c>level</c>,
/// <c>code</c>, <c>parent</c> (a node reference, or null), <c>ratedCapacityKva</c>, <c>location</c> (GeoJSON in WGS 84:
/// a <c>Point</c>, or a feeder's <c>LineString</c>; null when not recorded), and the level's own attributes as in
/// <see cref="Contracts.Snapshots.TopologyNodeSnapshot"/>.</item>
/// <item>One <c>asset</c> per asset, after every node: the members of <c>GET /api/topology/assets/{code}</c>, then
/// <c>gridState</c> (<c>state</c>, <c>causeNode</c>, <c>causeAssetId</c>, <c>isRegistryEligible</c>) and, at the
/// <c>components</c> detail, <c>components</c> (<c>technologyType</c>, <c>hardwareProfileCode</c>, <c>unitCount</c>,
/// <c>ratedKw</c>, <c>ratedKwh</c>).</item>
/// <item><c>end</c>: <c>nodeCount</c>, <c>assetCount</c>. The completeness marker: a response without it was cut short
/// (ex. the database failed mid-stream), and the client must discard it.</item>
/// </list>
/// The body holds nothing that changes between calls, so the same arguments with a pinned <c>asOf</c> give the same bytes.
/// </summary>
internal static class GetTopologySnapshotEndpoint
{
    public const string ContentType = "application/x-ndjson";

    public static void Map(IEndpointRouteBuilder group) =>
        group.MapGet("/snapshot", HandleAsync).WithName("GetTopologySnapshot");

    private static Task HandleAsync(
        HttpContext context, string? level, string? code, string? detail, string? asOf, GetTopologySnapshotHandler handler) =>
        throw new NotImplementedException("p1-s01g");
}
