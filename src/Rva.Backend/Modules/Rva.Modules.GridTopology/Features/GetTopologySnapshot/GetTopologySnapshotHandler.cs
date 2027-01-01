using Rva.Modules.GridTopology.Contracts;
using Rva.Modules.GridTopology.Contracts.Snapshots;
using Rva.SharedKernel.Results;

namespace Rva.Modules.GridTopology.Features.GetTopologySnapshot;

/// <summary>
/// <see cref="IGridTopologyQueries.GetTopologySnapshotAsync"/>: the subtree under one node at one topology version, at a
/// D15 detail level, with each commissioned asset's effective grid state. Every statement reads one version: the
/// <c>_as_of</c> functions for a pinned time, one REPEATABLE READ transaction for a current read (X6).
/// </summary>
internal sealed class GetTopologySnapshotHandler
{
    public Task<Result<TopologySnapshot>> HandleAsync(
        string level, string code, string detail, DateTimeOffset? asOf, CancellationToken cancellationToken) =>
        throw new NotImplementedException("p1-s01g");
}
