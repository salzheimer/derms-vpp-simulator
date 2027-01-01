namespace Rva.Modules.GridTopology.Contracts.Snapshots;

/// <summary>A location in WGS 84 (SRID 4326, the SRID of every topology location), in degrees.</summary>
/// <param name="Longitude">Degrees east; negative = west.</param>
/// <param name="Latitude">Degrees north; negative = south.</param>
public sealed record GeoPoint(double Longitude, double Latitude);
