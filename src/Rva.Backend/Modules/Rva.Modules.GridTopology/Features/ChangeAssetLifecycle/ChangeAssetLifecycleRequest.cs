namespace Rva.Modules.GridTopology.Features.ChangeAssetLifecycle;

/// <summary>
/// The body of <c>POST /api/topology/assets/{code}/lifecycle</c>. Every member is nullable so the handler, not model
/// binding, reports what is missing or wrong.
/// </summary>
/// <param name="State">The lifecycle state to move to: installed, commissioned, or decommissioned (D7).</param>
/// <param name="InServiceDate">yyyy-MM-dd; required to commission, not after today in the utility time zone (D18).</param>
/// <param name="DecommissionedDate">yyyy-MM-dd; required to decommission, not after today in the utility time zone
/// and not before the in-service date.</param>
/// <param name="Reason">Why the lifecycle changed: the change reason, 1 to 255 characters.</param>
internal sealed record ChangeAssetLifecycleRequest(
    string? State,
    string? InServiceDate,
    string? DecommissionedDate,
    string? Reason);
