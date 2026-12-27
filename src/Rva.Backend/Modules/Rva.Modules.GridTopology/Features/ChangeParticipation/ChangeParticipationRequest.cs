namespace Rva.Modules.GridTopology.Features.ChangeParticipation;

/// <summary>
/// The body of <c>POST /api/topology/assets/{code}/participation</c>. Every member is nullable so the handler, not
/// model binding, reports what is missing or wrong.
/// </summary>
/// <param name="State">The participation state to move to: not_enrolled, active, suspended, or opted_out (D8).</param>
/// <param name="Reason">Why participation changed: the change reason, 1 to 255 characters; suspending needs one (D8).</param>
internal sealed record ChangeParticipationRequest(string? State, string? Reason);
