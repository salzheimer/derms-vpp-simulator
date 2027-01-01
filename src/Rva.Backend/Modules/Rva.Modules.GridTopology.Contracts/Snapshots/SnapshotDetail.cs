namespace Rva.Modules.GridTopology.Contracts.Snapshots;

/// <summary>
/// How much a topology snapshot holds (D15). The GridTopology contract's own vocabulary: Simulation maps its
/// <c>simulation.detail_levels</c> value onto one of these, since that table belongs to another module.
/// </summary>
public static class SnapshotDetail
{
    /// <summary>The grid nodes of the scope only, with their ratings and locations; no assets.</summary>
    public const string Nodes = "nodes";

    /// <summary>The nodes, and every commissioned asset in the scope with its effective grid state.</summary>
    public const string Assets = "assets";

    /// <summary>As <see cref="Assets"/>, and each asset's components.</summary>
    public const string Components = "components";

    /// <summary>Every detail level, least detail first.</summary>
    public static IReadOnlyList<string> All { get; } = [Nodes, Assets, Components];

    /// <summary>Whether <paramref name="detail"/> is one of <see cref="All"/>, compared ordinally.</summary>
    public static bool IsKnown(string? detail) => throw new NotImplementedException("p1-s01g");
}
