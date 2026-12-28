namespace Rva.Modules.GridTopology.Features.RegisterAsset;

/// <summary>
/// The body of <c>POST /api/topology/assets</c>. Exactly one of the four connection codes is set. Every member is
/// nullable so the handler, not model binding, reports what is missing or wrong.
/// </summary>
/// <param name="Code">The asset's natural code, 1 to 50 characters; stays reserved after decommissioning.</param>
/// <param name="PremiseCode">The premise the asset connects at, behind or across its meter.</param>
/// <param name="NeighborhoodTransformerCode">The transformer secondary the asset connects to (ftm only).</param>
/// <param name="FeederCode">The feeder the asset connects to directly (ftm only).</param>
/// <param name="SubstationCode">The substation the asset connects at (ftm only).</param>
/// <param name="MicrogridCode">The utility-side microgrid the asset belongs to; null = none.</param>
/// <param name="InterconnectionType">btm, ftm, or atm.</param>
/// <param name="ControlProfileCode">The hardware profile commands go through; null = not recorded (D21).</param>
/// <param name="RatedPMinKw">Minimum real power at the connection point; negative = charging or import.</param>
/// <param name="RatedPMaxKw">Maximum real power at the connection point; positive = discharging or export.</param>
/// <param name="RatedKva">Apparent power rating at the connection point, above 0.</param>
/// <param name="ExportLimitKw">Per-system export limit, 0 or more; null = no limit beyond the rating.</param>
/// <param name="Components">What the asset is made of: 1 to 100 components.</param>
/// <param name="Reason">Why the asset is registered: the change reason, 1 to 255 characters.</param>
internal sealed record RegisterAssetRequest(
    string? Code,
    string? PremiseCode,
    string? NeighborhoodTransformerCode,
    string? FeederCode,
    string? SubstationCode,
    string? MicrogridCode,
    string? InterconnectionType,
    string? ControlProfileCode,
    double? RatedPMinKw,
    double? RatedPMaxKw,
    double? RatedKva,
    double? ExportLimitKw,
    IReadOnlyList<RegisterAssetRequest.Component>? Components,
    string? Reason)
{
    /// <param name="TechnologyType">A technology type code, ex. bess, solar_pv.</param>
    /// <param name="HardwareProfileCode">An energy product of that technology; null = generic equipment.</param>
    /// <param name="UnitCount">Number of identical units, above 0.</param>
    /// <param name="RatedKw">Installed total real power (PV kW-dc or battery power); null = not recorded.</param>
    /// <param name="RatedKwh">Installed total usable energy, storage only; null = not storage or not recorded.</param>
    internal sealed record Component(
        string? TechnologyType,
        string? HardwareProfileCode,
        int? UnitCount,
        double? RatedKw,
        double? RatedKwh);
}
