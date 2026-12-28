using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Rva.Modules.GridTopology.Features.ChangeAssetLifecycle;

/// <summary>
/// <c>POST /api/topology/assets/{code}/lifecycle</c>: installs, commissions, or decommissions an asset (D7), with its
/// <c>AssetUpdated.v1</c> or <c>AssetDecommissioned.v1</c> outbox row in the same transaction. 200 OK; a command
/// already in effect is a 200 no-op (D9); problem+json otherwise.
/// </summary>
internal static class ChangeAssetLifecycleEndpoint
{
    public static void Map(IEndpointRouteBuilder group) =>
        group.MapPost("/assets/{code}/lifecycle", HandleAsync).WithName("ChangeAssetLifecycle");

    private static Task<IResult> HandleAsync(string code, ChangeAssetLifecycleRequest request, CancellationToken cancellationToken) =>
        throw new NotImplementedException();
}
