using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Rva.Modules.GridTopology.Http;

namespace Rva.Modules.GridTopology.Features.RegisterAsset;

/// <summary>
/// <c>POST /api/topology/assets</c>: registers an asset, planned and not enrolled, with its <c>AssetRegistered.v1</c>
/// outbox row in the same transaction. 201 Created with <c>Location: /api/topology/assets/{code}</c>; an identical
/// re-registration is a 200 no-op (D9); problem+json otherwise.
/// </summary>
internal static class RegisterAssetEndpoint
{
    public static void Map(IEndpointRouteBuilder group) =>
        group.MapPost("/assets", HandleAsync).WithName("RegisterAsset");

    // The body is read here, not bound, so a body that cannot be read is RequestBodyInvalid (Y8).
    private static async Task<IResult> HandleAsync(HttpRequest httpRequest, RegisterAssetHandler handler, CancellationToken cancellationToken)
    {
        var request = await RequestBody.ReadAsync<RegisterAssetRequest>(httpRequest, cancellationToken);
        if (request.IsFailure)
            return request.Error.ToProblem();

        var result = await handler.HandleAsync(request.Value, cancellationToken);
        if (result.IsFailure)
            return result.Error.ToProblem();
        return result.Value
            ? TypedResults.Created($"/api/topology/assets/{Uri.EscapeDataString(request.Value.Code!)}")
            : TypedResults.Ok();
    }
}
