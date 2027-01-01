namespace Rva.Modules.GridTopology.Contracts.Snapshots;

/// <summary>A route in WGS 84 (SRID 4326), ex. a feeder's circuit: its points in order along the line.</summary>
public sealed record GeoLine(IReadOnlyList<GeoPoint> Points);
