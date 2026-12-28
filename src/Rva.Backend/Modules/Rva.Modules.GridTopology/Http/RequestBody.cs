using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using Rva.Modules.GridTopology.Contracts;
using Rva.SharedKernel.Results;

namespace Rva.Modules.GridTopology.Http;

/// <summary>
/// Reads a GridTopology request body, so a body that cannot be read is a 400 with the module's
/// <see cref="GridTopologyErrors.RequestBodyInvalid"/> code (X-04, Y8) rather than the framework's bare 400. Every
/// endpoint with a body reads it here instead of binding it as a parameter.
/// </summary>
internal static class RequestBody
{
    /// <summary>
    /// camelCase members, matched without regard to case; numbers only from JSON numbers (never from strings), so
    /// <c>"NaN"</c>, <c>"Infinity"</c>, and <c>"5"</c> are not numbers; NaN, Infinity, and a number too large for a
    /// double are not JSON. Unknown members are ignored.
    /// </summary>
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.Strict,
    };

    /// <summary>
    /// The body as <typeparamref name="T"/>; Validation <see cref="GridTopologyErrors.RequestBodyInvalid"/> when it is
    /// empty, <c>null</c>, malformed, or has a member of the wrong type. The message names the JSON path at fault, never
    /// the parser's own text, which names internal types.
    /// </summary>
    public static async Task<Result<T>> ReadAsync<T>(HttpRequest request, CancellationToken cancellationToken) where T : class
    {
        try
        {
            var body = await JsonSerializer.DeserializeAsync<T>(request.Body, Options, cancellationToken);
            if (body is null)
                return Error.Validation(GridTopologyErrors.RequestBodyInvalid, "The request needs a JSON object body.");
            return body;
        }
        catch (JsonException ex)
        {
            return Error.Validation(GridTopologyErrors.RequestBodyInvalid,
                string.IsNullOrEmpty(ex.Path) || ex.Path == "$"
                    ? "The request body is not a valid JSON object."
                    : $"The request body cannot be read at {ex.Path}: malformed JSON, or a member of the wrong type.");
        }
    }
}
