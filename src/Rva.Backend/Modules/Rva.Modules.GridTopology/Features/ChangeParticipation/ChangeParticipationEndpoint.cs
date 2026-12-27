using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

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

    private static Task<IResult> HandleAsync(string code, ChangeParticipationRequest request, CancellationToken cancellationToken) =>
        throw new NotImplementedException();
}
