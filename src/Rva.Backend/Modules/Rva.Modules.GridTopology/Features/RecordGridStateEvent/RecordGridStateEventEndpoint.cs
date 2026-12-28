using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Rva.Modules.GridTopology.Http;

namespace Rva.Modules.GridTopology.Features.RecordGridStateEvent;

/// <summary><c>POST /api/topology/grid-state-events</c>: records a change in a node's or an asset's grid state.</summary>
internal static class RecordGridStateEventEndpoint
{
    public static void Map(IEndpointRouteBuilder group) =>
        group.MapPost("/grid-state-events", HandleAsync).WithName("RecordGridStateEvent");

    /// <summary>
    /// 201 Created with no body once the event is stored; problem+json otherwise. The body is read here, not bound, so a
    /// body that cannot be read is RequestBodyInvalid (Y8).
    /// </summary>
    private static async Task<IResult> HandleAsync(
        HttpRequest httpRequest, RecordGridStateEventHandler handler, CancellationToken cancellationToken)
    {
        var request = await RequestBody.ReadAsync<RecordGridStateEventRequest>(httpRequest, cancellationToken);
        if (request.IsFailure)
            return request.Error.ToProblem();

        var result = await handler.HandleAsync(request.Value, cancellationToken);
        return result.IsSuccess ? TypedResults.Created() : result.Error.ToProblem();
    }
}
