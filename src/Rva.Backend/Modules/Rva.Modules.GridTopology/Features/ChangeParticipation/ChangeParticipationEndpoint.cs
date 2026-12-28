using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Rva.Modules.GridTopology.Http;

namespace Rva.Modules.GridTopology.Features.ChangeParticipation;

/// <summary>
/// <c>POST /api/topology/assets/{code}/participation</c>: changes an asset's program participation (D8), with its
/// <c>AssetUpdated.v1</c> outbox row in the same transaction. 200 OK; a command already in effect is a 200 no-op
/// (D9); problem+json otherwise.
/// </summary>
internal static class ChangeParticipationEndpoint
{
    public static void Map(IEndpointRouteBuilder group) =>
        group.MapPost("/assets/{code}/participation", HandleAsync).WithName("ChangeParticipation");

    // The body is read here, not bound, so a body that cannot be read is RequestBodyInvalid (Y8).
    private static async Task<IResult> HandleAsync(
        string code, HttpRequest httpRequest, ChangeParticipationHandler handler, CancellationToken cancellationToken)
    {
        var request = await RequestBody.ReadAsync<ChangeParticipationRequest>(httpRequest, cancellationToken);
        if (request.IsFailure)
            return request.Error.ToProblem();

        var result = await handler.HandleAsync(code, request.Value, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok() : result.Error.ToProblem();
    }
}
