using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Rva.Modules.GridTopology.Contracts;
using Rva.Modules.GridTopology.Integration.Tests.Hosting;
using Rva.Modules.GridTopology.Integration.Tests.Infrastructure;
using static Rva.Modules.GridTopology.Integration.Tests.Infrastructure.AssetWrites;

namespace Rva.Modules.GridTopology.Integration.Tests.Features;

/// <summary>
/// E-18 (and Y8): on every GridTopology endpoint with a body (<c>POST /assets</c>, <c>/assets/{code}/lifecycle</c>,
/// <c>/assets/{code}/participation</c>, and <c>/grid-state-events</c>), malformed JSON, members of the wrong type,
/// NaN or Infinity, no body, missing members, and codes over 50 characters are a 400 problem+json with a module
/// <c>code</c> (X-04), never the framework's bare 400, and write nothing. A body that cannot bind is
/// <see cref="GridTopologyErrors.RequestBodyInvalid"/>; a member that binds but is missing or too long gets the code of
/// the check it fails.
/// </summary>
public class RequestBodyTests(PostgresContainerFixture postgres)
{
    private const string GridStateEvents = "/api/topology/grid-state-events";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Recently =>
        DateTimeOffset.UtcNow.AddMinutes(-10).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Every route with a body; the asset routes name fixture A's asset.</summary>
    public static TheoryData<string> Routes => new()
    {
        Assets,
        Lifecycle(FixtureCodes.FixtureAAsset),
        Participation(FixtureCodes.FixtureAAsset),
        GridStateEvents,
    };

    // ------------------------------------------------------------------ bodies that cannot bind

    public static TheoryData<string, string> Unreadable
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var route in new[] { Assets, Lifecycle(FixtureCodes.FixtureAAsset), Participation(FixtureCodes.FixtureAAsset), GridStateEvents })
            {
                data.Add(route, "{\"state\": ");                     // truncated
                data.Add(route, "{state: \"active\"}");             // unquoted member name
                data.Add(route, "[1, 2, 3]");                        // an array, not an object
                data.Add(route, "\"active\"");                       // a string, not an object
                data.Add(route, "{\"reason\": \"x\",}");             // trailing comma
            }
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Unreadable))]
    public async Task Malformed_json_is_400_with_a_module_code(string route, string json) =>
        await AssertRejectedAsync(client => PostRawAsync(client, route, json), GridTopologyErrors.RequestBodyInvalid);

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task No_body_is_400_with_a_module_code(string route) =>
        await AssertRejectedAsync(client => client.PostAsync(route, new StringContent("", System.Text.Encoding.UTF8, "application/json"), Token),
            GridTopologyErrors.RequestBodyInvalid);

    public static TheoryData<string, string> WrongTypes => new()
    {
        { Assets, """{"code": 5}""" },
        { Assets, """{"code": "E18-A", "ratedKva": "big"}""" },
        { Assets, """{"code": "E18-A", "ratedKva": true}""" },
        { Assets, """{"code": "E18-A", "components": {"technologyType": "bess"}}""" },        // an object, not a list
        { Assets, """{"code": "E18-A", "components": [{"unitCount": "two"}]}""" },
        { Assets, """{"code": "E18-A", "components": [{"unitCount": 1.5}]}""" },              // not an integer
        { Assets, """{"code": ["E18-A"]}""" },
        { Lifecycle(FixtureCodes.FixtureAAsset), """{"state": 3, "reason": "x"}""" },
        { Lifecycle(FixtureCodes.FixtureAAsset), """{"state": "installed", "inServiceDate": 20250301, "reason": "x"}""" },
        { Participation(FixtureCodes.FixtureAAsset), """{"state": true, "reason": "x"}""" },
        { Participation(FixtureCodes.FixtureAAsset), """{"state": "active", "reason": {"text": "x"}}""" },
        { GridStateEvents, """{"node": "FXD-FDR", "state": "disconnected", "occurredAt": "2026-11-07T08:00:00Z", "reason": "x"}""" },
        { GridStateEvents, """{"assetCode": "FXA-ASSET", "state": 7, "occurredAt": "2026-11-07T08:00:00Z", "reason": "x"}""" },
        { GridStateEvents, """{"assetCode": "FXA-ASSET", "state": "disconnected", "occurredAt": 12, "reason": "x"}""" },
        { GridStateEvents, """{"node": {"level": 1, "code": "FXD-FDR"}, "state": "disconnected", "occurredAt": "2026-11-07T08:00:00Z", "reason": "x"}""" },
    };

    [Theory]
    [MemberData(nameof(WrongTypes))]
    public async Task A_member_of_the_wrong_type_is_400_with_a_module_code(string route, string json) =>
        await AssertRejectedAsync(client => PostRawAsync(client, route, json), GridTopologyErrors.RequestBodyInvalid);

    // NaN and Infinity are not JSON numbers. As bare literals the JSON is malformed; as strings they are not numbers.
    [Theory]
    [InlineData("ratedKva", "NaN")]
    [InlineData("ratedPMaxKw", "Infinity")]
    [InlineData("ratedPMinKw", "-Infinity")]
    [InlineData("ratedKva", "\"NaN\"")]
    [InlineData("ratedPMaxKw", "\"Infinity\"")]
    [InlineData("exportLimitKw", "\"-Infinity\"")]
    public async Task NaN_or_infinity_in_a_rating_is_400_with_a_module_code(string member, string literal) =>
        await AssertRejectedAsync(client => PostRawAsync(client, Assets, WithRawMember(member, literal)), GridTopologyErrors.RequestBodyInvalid);

    [Fact]
    public async Task NaN_or_infinity_in_a_component_rating_is_400_with_a_module_code() =>
        await AssertRejectedAsync(client => PostRawAsync(client, Assets,
            WithRawMember("components", """[{"technologyType": "bess", "unitCount": 1, "ratedKw": "NaN", "ratedKwh": 10}]""")),
            GridTopologyErrors.RequestBodyInvalid);

    // A number too large for a double reads as infinity, or fails to read; either way a 400 with a module code,
    // never a 500 from a unit that rejects infinity.
    [Theory]
    [InlineData("ratedKva")]
    [InlineData("ratedPMaxKw")]
    public async Task A_rating_that_overflows_to_infinity_is_400_with_a_module_code(string member)
    {
        var (database, host) = await StartAsync();
        await using var _ = host;
        using var client = host.CreateClient();
        var before = await CountRowsAsync(database);

        var response = await PostRawAsync(client, Assets, WithRawMember(member, "1e400"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var code = await ProblemCodeAsync(response);
        Assert.Contains(code, new[] { GridTopologyErrors.RequestBodyInvalid, GridTopologyErrors.AssetRatingsInvalid });
        await ProblemAssertions.AssertSanitizedProblemAsync(response, HttpStatusCode.BadRequest, code);
        Assert.Equal(before, await CountRowsAsync(database));
    }

    // ------------------------------------------------------------------ members that bind but are missing or too long

    [Theory]
    [InlineData("code", GridTopologyErrors.AssetCodeInvalid)]
    [InlineData("interconnectionType", GridTopologyErrors.InterconnectionTypeUnknown)]
    [InlineData("ratedPMinKw", GridTopologyErrors.AssetRatingsInvalid)]
    [InlineData("ratedPMaxKw", GridTopologyErrors.AssetRatingsInvalid)]
    [InlineData("ratedKva", GridTopologyErrors.AssetRatingsInvalid)]
    [InlineData("reason", GridTopologyErrors.ChangeReasonInvalid)]
    public async Task A_registration_missing_a_required_member_is_400_naming_it(string member, string code)
    {
        var body = FixtureAShaped("E18-MISSING");
        body.Remove(member);

        var problem = await AssertRejectedAsync(client => PostAsync(client, Assets, body), code);
        if (member.StartsWith("rated", StringComparison.Ordinal))
            Assert.Contains(member, problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_empty_registration_object_is_400_with_a_module_code() =>
        await AssertRejectedAsync(client => PostRawAsync(client, Assets, "{}"), GridTopologyErrors.AssetCodeInvalid);

    [Fact]
    public async Task A_component_without_a_technology_type_is_400() =>
        await AssertRejectedAsync(client => PostAsync(client, Assets, WithComponents(Component(null, null, 1, 5, 10))),
            GridTopologyErrors.AssetComponentsInvalid);

    [Fact]
    public async Task A_component_with_an_unknown_technology_type_is_400() =>
        await AssertRejectedAsync(client => PostAsync(client, Assets, WithComponents(Component("fusion", null, 1, 5, 10))),
            GridTopologyErrors.AssetComponentsInvalid);

    [Theory]
    [InlineData("xtm")]
    [InlineData("BTM")]
    public async Task An_unknown_interconnection_type_is_400(string interconnection)
    {
        var body = FixtureAShaped("E18-IC");
        body["interconnectionType"] = interconnection;

        await AssertRejectedAsync(client => PostAsync(client, Assets, body), GridTopologyErrors.InterconnectionTypeUnknown);
    }

    [Theory]
    [InlineData("{}", GridTopologyErrors.LifecycleStateUnknown)]
    [InlineData("""{"reason": "x"}""", GridTopologyErrors.LifecycleStateUnknown)]
    public async Task A_lifecycle_change_missing_its_state_is_400(string json, string code) =>
        await AssertRejectedAsync(client => PostRawAsync(client, Lifecycle(FixtureCodes.FixtureAAsset), json), code);

    [Theory]
    [InlineData("{}", GridTopologyErrors.ParticipationStateUnknown)]
    [InlineData("""{"reason": "x"}""", GridTopologyErrors.ParticipationStateUnknown)]
    public async Task A_participation_change_missing_its_state_is_400(string json, string code) =>
        await AssertRejectedAsync(client => PostRawAsync(client, Participation(FixtureCodes.FixtureAAsset), json), code);

    [Fact]
    public async Task An_asset_code_of_50_characters_is_accepted_and_51_is_400()
    {
        var (database, host) = await StartAsync();
        await using var _ = host;
        using var client = host.CreateClient();

        var tooLong = await PostAsync(client, Assets, FixtureAShaped(new string('C', 51)));
        await ProblemAssertions.AssertSanitizedProblemAsync(tooLong, HttpStatusCode.BadRequest, GridTopologyErrors.AssetCodeInvalid);
        Assert.Equal(0L, await database.CountAsync("topology.outbox_messages", Token));

        var longest = await PostAsync(client, Assets, FixtureAShaped(new string('C', 50)));
        Assert.Equal(HttpStatusCode.Created, longest.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_blank_asset_code_is_400(string code) =>
        await AssertRejectedAsync(client => PostAsync(client, Assets, FixtureAShaped(code)), GridTopologyErrors.AssetCodeInvalid);

    [Theory]
    [InlineData("premiseCode", "btm")]
    [InlineData("feederCode", "ftm")]
    public async Task A_connection_code_over_50_characters_is_400(string member, string interconnection)
    {
        var body = FixtureAShaped("E18-CONN");
        body.Remove("premiseCode");
        body[member] = new string('N', 51);
        body["interconnectionType"] = interconnection;

        await AssertRejectedAsync(client => PostAsync(client, Assets, body), GridTopologyErrors.AssetConnectionInvalid);
    }

    // Y8 on the existing endpoint: a node or asset code over 50 characters is a malformed target (Y4), not an unknown one.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_grid_state_event_target_code_over_50_characters_is_400(bool node)
    {
        var longCode = new string('T', 51);
        object body = node
            ? new { node = new { level = GridNodeLevels.Feeder, code = longCode }, assetCode = (string?)null, state = GridStates.ConnectedDeenergized, occurredAt = Recently, reason = "breaker trip" }
            : new { node = (object?)null, assetCode = longCode, state = GridStates.Disconnected, occurredAt = Recently, reason = "inverter report" };

        await AssertRejectedAsync(client => client.PostAsJsonAsync(GridStateEvents, body, Token), GridTopologyErrors.GridStateTargetInvalid);
    }

    // ------------------------------------------------------------------ helpers

    private async Task<(TestDatabase Database, TopologyHostFactory Host)> StartAsync()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        return (database, new TopologyHostFactory(database.ConnectionString));
    }

    /// <summary>Sends the request, checks a sanitized 400 with <paramref name="code"/>, and that nothing was written. Returns the problem.</summary>
    private async Task<JsonElement> AssertRejectedAsync(Func<HttpClient, Task<HttpResponseMessage>> send, string code)
    {
        var (database, host) = await StartAsync();
        await using var _ = host;
        using var client = host.CreateClient();
        var before = await CountRowsAsync(database);

        var response = await send(client);

        var text = await response.Content.ReadAsStringAsync(Token);
        await ProblemAssertions.AssertSanitizedProblemAsync(response, HttpStatusCode.BadRequest, code);
        Assert.Equal(before, await CountRowsAsync(database));
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<string> ProblemCodeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() ?? "" : "";
    }

    /// <summary>A valid fixture-A-shaped registration whose <paramref name="member"/> is the raw JSON <paramref name="literal"/>.</summary>
    private static string WithRawMember(string member, string literal)
    {
        var body = FixtureAShaped("E18-RAW");
        body[member] = "__RAW__";
        return JsonSerializer.Serialize(body).Replace("\"__RAW__\"", literal, StringComparison.Ordinal);
    }

    private static Dictionary<string, object?> WithComponents(params Dictionary<string, object?>[] components)
    {
        var body = FixtureAShaped("E18-COMP");
        body["components"] = components.Cast<object?>().ToList();
        return body;
    }
}
