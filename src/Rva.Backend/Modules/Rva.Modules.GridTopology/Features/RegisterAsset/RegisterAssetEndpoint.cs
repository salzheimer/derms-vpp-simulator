using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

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

    private static Task<IResult> HandleAsync(RegisterAssetRequest request, CancellationToken cancellationToken) =>
        throw new NotImplementedException();
}
