using Rva.Modules.GridTopology.Contracts.Snapshots;

namespace Rva.Modules.GridTopology.Tests.Features;

/// <summary>G-11 (D15): the snapshot detail levels callers validate against, as the module does.</summary>
public class SnapshotDetailTests
{
    [Theory]
    [InlineData(SnapshotDetail.Nodes)]
    [InlineData(SnapshotDetail.Assets)]
    [InlineData(SnapshotDetail.Components)]
    public void Each_contract_detail_level_is_known(string detail) =>
        Assert.True(SnapshotDetail.IsKnown(detail));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hierarchy")]                 // simulation.detail_levels codes are Simulation's, mapped by it (D15)
    [InlineData("assets_with_components")]
    [InlineData("Assets")]                    // ordinal
    [InlineData(" assets")]
    public void Anything_else_is_unknown(string? detail) =>
        Assert.False(SnapshotDetail.IsKnown(detail));

}
