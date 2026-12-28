using System.Net;
using System.Text.Json;
using Rva.Modules.GridTopology.Contracts;
using Rva.Modules.GridTopology.Integration.Tests.Hosting;
using Rva.Modules.GridTopology.Integration.Tests.Infrastructure;
using static Rva.Modules.GridTopology.Integration.Tests.Infrastructure.AssetWrites;

namespace Rva.Modules.GridTopology.Integration.Tests.Features;

/// <summary>
/// E-01 to E-04, E-08, E-10 to E-17, E-16c: <c>POST /api/topology/assets</c> through the real host on fixtures A-D.
/// Every rejected request is problem+json with the module's code and writes nothing: no asset, component, history, or
/// outbox row. Every accepted one leaves each new asset version with its outbox event (U1, E-36).
/// </summary>
public class RegisterAssetTests(PostgresContainerFixture postgres)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // ------------------------------------------------------------------ E-01 to E-04, E-16c: success

    [Fact]
    public async Task E01_a_fixture_A_shaped_asset_is_registered_planned_and_not_enrolled_with_its_event_in_the_same_transaction()
    {
        var (database, host) = await StartAsync();
        await using var _ = host;
        using var client = host.CreateClient();
        var since = await database.NowAsync(Token);

        var response = await PostAsync(client, Assets, FixtureAShaped("E01-HOME"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        Assert.EndsWith(Location("E01-HOME"), response.Headers.Location.OriginalString, StringComparison.Ordinal);

        Assert.Equal(new AssetState("planned", "not_enrolled", null, null), await StateAsync(database, "E01-HOME"));
        var assetId = await AssetIdAsync(database, "E01-HOME");
        Assert.Equal(2L, await database.ScalarAsync<long>($"SELECT count(*) FROM topology.asset_components WHERE asset_id = {assetId}", Token));
        Assert.Equal(-7.6, await database.ScalarAsync<double>($"SELECT rated_p_min_kw FROM topology.assets WHERE asset_id = {assetId}", Token));
        Assert.Equal("fxa_hybrid_inverter_7_6", await database.ScalarAsync<string>(
            $"SELECT h.hardware_profile_code FROM topology.assets a JOIN topology.hardware_profiles h ON h.hardware_profile_id = a.control_hardware_profile_id WHERE a.asset_id = {assetId}", Token));

        // One AssetRegistered.v1 row, written by the same transaction as the asset and its components (D19).
        var row = Assert.Single(await OutboxRowsAsync(database));
        Assert.Equal("AssetRegistered.v1", row.EventType);
        Assert.Equal(await AssetWrittenByAsync(database, "E01-HOME"), row.WrittenBy);
        Assert.Equal(row.WrittenBy, await database.ScalarAsync<string>(
            $"SELECT string_agg(DISTINCT xmin::text, ',') FROM topology.asset_components WHERE asset_id = {assetId}", Token));

        var payload = row.Payload;
        Assert.Equal(row.EventId, payload.GetProperty("eventId").GetGuid());
        Assert.Equal(assetId, payload.GetProperty("assetId").GetInt64());
        Assert.Equal("E01-HOME", payload.GetProperty("assetCode").GetString());
        Assert.Equal(new[] { "bess", "solar_pv" }, payload.GetProperty("technologies").EnumerateArray().Select(t => t.GetString()!).Order(StringComparer.Ordinal));
        Assert.Equal("btm", payload.GetProperty("interconnectionType").GetString());
        Assert.Equal(-7.6, payload.GetProperty("ratedPMinKw").GetDouble());
        Assert.Equal(7.6, payload.GetProperty("ratedPMaxKw").GetDouble());
        Assert.Equal(7.6, payload.GetProperty("ratedKva").GetDouble());
        Assert.Equal(JsonValueKind.Null, payload.GetProperty("exportLimitKw").ValueKind);
        Assert.Equal("planned", payload.GetProperty("lifecycleState").GetString());
        Assert.Equal("not_enrolled", payload.GetProperty("participationState").GetString());

        Assert.Equal(1, await AssertEveryVersionHasItsEventAsync(database, since));
    }

    [Fact]
    public async Task E02_a_feeder_connected_front_of_meter_community_battery_is_registered()
    {
        var (database, host) = await StartAsync();
        await using var _ = host;
        using var client = host.CreateClient();
        var since = await database.NowAsync(Token);

        var response = await PostAsync(client, Assets, FrontOfMeterBattery("E02-COMM-BESS", "feederCode", "FXD-FDR-2"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("FXD-FDR-2", await database.ScalarAsync<string>(
            "SELECT f.feeder_code FROM topology.assets a JOIN topology.feeders f USING (feeder_id) WHERE a.asset_code = 'E02-COMM-BESS'", Token));
        Assert.Equal("ftm", await database.ScalarAsync<string>(
            "SELECT i.internal_code FROM topology.assets a JOIN topology.interconnection_types i USING (interconnection_type_id) WHERE a.asset_code = 'E02-COMM-BESS'", Token));
        Assert.Equal(1, await AssertEveryVersionHasItsEventAsync(database, since));
    }

    [Theory]
    [InlineData("premiseCode", "FXD-HOME-02", "btm")]          // a home under the microgrid's feeder
    [InlineData("neighborhoodTransformerCode", "FXD-XFMR-2", "ftm")]
    [InlineData("feederCode", "FXD-FDR", "ftm")]               // the microgrid's own feeder
    public async Task E03_a_member_of_a_feeder_microgrid_is_registered(string connectionMember, string connectionCode, string interconnection)
    {
        var (database, host) = await StartAsync();
        await using var _ = host;
        using var client = host.CreateClient();
        var since = await database.NowAsync(Token);
        var body = Connected(Battery("E03-MEMBER"), connectionMember, connectionCode, interconnection);
        body["microgridCode"] = "FXD-MG";

        var response = await PostAsync(client, Assets, body);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("FXD-MG", await MicrogridOfAsync(database, "E03-MEMBER"));
        Assert.Equal(1, await AssertEveryVersionHasItsEventAsync(database, since));
    }

    [Theory]
    [InlineData("premiseCode", "FXD-HOME-03", "btm")]
    [InlineData("feederCode", "FXD-FDR-2", "ftm")]             // another feeder under the same substation
    [InlineData("substationCode", "FXD-SUB", "ftm")]
    public async Task E03b_a_member_of_a_substation_microgrid_is_registered(string connectionMember, string connectionCode, string interconnection)
    {
        var (database, host) = await StartAsync();
        await using var _ = host;
        await InsertSubstationMicrogridAsync(database, "E-SUB-MG", "FXD-SUB");
        using var client = host.CreateClient();
        var since = await database.NowAsync(Token);
        var body = Connected(Battery("E03B-MEMBER"), connectionMember, connectionCode, interconnection);
        body["microgridCode"] = "E-SUB-MG";

        var response = await PostAsync(client, Assets, body);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("E-SUB-MG", await MicrogridOfAsync(database, "E03B-MEMBER"));
        Assert.Equal(1, await AssertEveryVersionHasItsEventAsync(database, since));
    }

    // GT-11: the sign convention is negative = charging or import, so a PV-only asset has p_min = 0 and an EV charger p_max = 0.
    [Theory]
    [InlineData("E04-PV", 0.0, 5.0, 5.0, "solar_pv")]
    [InlineData("E04-EVSE", -11.5, 0.0, 11.5, "evse")]
    [InlineData("E04-V2G", -11.5, 11.5, 11.5, "evse")]
    [InlineData("E04-BESS", -5.0, 5.0, 5.0, "bess")]
    public async Task E04_every_sign_convention_is_accepted(string code, double pMin, double pMax, double kva, string technology)
    {
        var (database, host) = await StartAsync();
        await using var _ = host;
        using var client = host.CreateClient();
        var body = Battery(code);
        body["ratedPMinKw"] = pMin;
        body["ratedPMaxKw"] = pMax;
        body["ratedKva"] = kva;
        body["components"] = new List<object?> { Component(technology, null, 1, kva, technology == "bess" ? 10.0 : null) };

        var response = await PostAsync(client, Assets, body);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(pMin, await database.ScalarAsync<double>($"SELECT rated_p_min_kw FROM topology.assets WHERE asset_code = '{code}'", Token));
        Assert.Equal(pMax, await database.ScalarAsync<double>($"SELECT rated_p_max_kw FROM topology.assets WHERE asset_code = '{code}'", Token));
    }

    [Fact]
    public async Task E16c_an_asset_without_a_control_profile_is_registered_with_no_control_manufacturer()
    {
        var (database, host) = await StartAsync();
        await using var _ = host;
        using var client = host.CreateClient();
        var body = FixtureAShaped("E16C-HOME");
        body.Remove("controlProfileCode");

        var response = await PostAsync(client, Assets, body);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(0L, await database.ScalarAsync<long>(
            "SELECT count(*) FROM topology.assets WHERE asset_code = 'E16C-HOME' AND control_hardware_profile_id IS NOT NULL", Token));
        var read = await client.GetAsync(Location("E16C-HOME"), Token);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var json = JsonDocument.Parse(await read.Content.ReadAsStringAsync(Token));
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("controlManufacturer").ValueKind);
    }

    [Fact]
    public async Task E15_one_hundred_components_are_accepted()
    {
        var (_, host) = await StartAsync();
        await using var __ = host;
        using var client = host.CreateClient();
        var body = Battery("E15-HUNDRED");
        body["components"] = Enumerable.Range(0, 100).Select(_ => (object?)Component("bess", null, 1, 0.05, 0.1)).ToList();

        var response = await PostAsync(client, Assets, body);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    // ------------------------------------------------------------------ E-08: identical re-registration (D9)

    [Fact]
    public async Task E08_an_identical_re_registration_is_a_200_that_writes_nothing()
    {
        var (database, host) = await StartAsync();
        await using var _ = host;
        using var client = host.CreateClient();
        var since = await database.NowAsync(Token);
        var first = await PostAsync(client, Assets, FixtureAShaped("E08-HOME"));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var afterFirst = await CountRowsAsync(database);

        var again = await PostAsync(client, Assets, FixtureAShaped("E08-HOME"));
        var thirdTime = await PostAsync(client, Assets, FixtureAShaped("E08-HOME"));

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(HttpStatusCode.OK, thirdTime.StatusCode);
        Assert.Equal(afterFirst, await CountRowsAsync(database));
        Assert.Single(await OutboxRowsAsync(database));
        Assert.Equal(1, await AssertEveryVersionHasItsEventAsync(database, since));
    }

    // ------------------------------------------------------------------ E-10: duplicate code (GT-10)

    [Fact]
    public async Task E10_an_existing_code_with_a_different_body_is_409()
    {
        var (database, host) = await StartAsync();
        await using var _ = host;
        using var client = host.CreateClient();
        var before = await CountRowsAsync(database);

        var response = await PostAsync(client, Assets, Battery(FixtureCodes.FixtureAAsset));

        await ProblemAssertions.AssertSanitizedProblemAsync(response, HttpStatusCode.Conflict, GridTopologyErrors.DuplicateCode);
        Assert.Equal(before, await CountRowsAsync(database));
    }

    [Fact]
    public async Task E10_a_decommissioned_assets_code_stays_reserved()
    {
        var (database, host) = await StartAsync();
        await using var _ = host;
        await InsertAssetAsync(database, "E10-RETIRED", "decommissioned", "not_enrolled", "2024-06-01", "2025-01-01");
        using var client = host.CreateClient();
        var before = await CountRowsAsync(database);

        var response = await PostAsync(client, Assets, FixtureAShaped("E10-RETIRED"));

        await ProblemAssertions.AssertSanitizedProblemAsync(response, HttpStatusCode.Conflict, GridTopologyErrors.DuplicateCode);
        Assert.Equal(before, await CountRowsAsync(database));
    }

    // ------------------------------------------------------------------ E-11 to E-17: expected failures

    public static TheoryData<string, string[]> ConnectionPoints => new()
    {
        { "none", [] },
        { "premise and transformer", ["premiseCode=FXA-PREM", "neighborhoodTransformerCode=FXA-XFMR"] },
        { "feeder and substation", ["feederCode=FXA-FDR", "substationCode=FXA-SUB"] },
        { "all four", ["premiseCode=FXA-PREM", "neighborhoodTransformerCode=FXA-XFMR", "feederCode=FXA-FDR", "substationCode=FXA-SUB"] },
        { "blank premise code", ["premiseCode=  "] },
    };

    [Theory]
    [MemberData(nameof(ConnectionPoints))]
    public async Task E11_zero_or_two_connection_points_is_400(string label, string[] connections)
    {
        var body = Battery($"E11-{label.Length}");
        body.Remove("premiseCode");
        body["interconnectionType"] = "ftm";
        foreach (var connection in connections)
            body[connection.Split('=')[0]] = connection.Split('=')[1];

        await AssertRejectedAsync(body, HttpStatusCode.BadRequest, GridTopologyErrors.AssetConnectionInvalid);
    }

    [Theory]
    [InlineData("premiseCode", "NO-SUCH-PREMISE", "btm")]
    [InlineData("neighborhoodTransformerCode", "NO-SUCH-XFMR", "ftm")]
    [InlineData("feederCode", "FXD-XFMR-1", "ftm")]           // exists, but as a transformer: codes are unique within a level only
    [InlineData("substationCode", "FXD-FDR", "ftm")]          // exists, but as a feeder
    public async Task E12_an_unknown_connection_node_is_422(string connectionMember, string connectionCode, string interconnection) =>
        await AssertRejectedAsync(Connected(Battery("E12-ASSET"), connectionMember, connectionCode, interconnection),
            HttpStatusCode.UnprocessableEntity, GridTopologyErrors.ConnectionNodeNotFound);

    [Fact]
    public async Task E12_an_unknown_microgrid_is_422()
    {
        var body = Battery("E12-MEMBER", "FXD-HOME-02");
        body["microgridCode"] = "NO-SUCH-MG";

        await AssertRejectedAsync(body, HttpStatusCode.UnprocessableEntity, GridTopologyErrors.MicrogridNotFound);
    }

    // GT-06: only a premise-connected asset may be behind or across the meter.
    [Theory]
    [InlineData("neighborhoodTransformerCode", "FXD-XFMR-1", "btm", null)]
    [InlineData("neighborhoodTransformerCode", "FXD-XFMR-1", "atm", null)]
    [InlineData("feederCode", "FXD-FDR-2", "btm", null)]
    [InlineData("feederCode", "FXD-FDR-2", "atm", null)]
    [InlineData("substationCode", "FXD-SUB", "btm", null)]
    [InlineData("substationCode", "FXD-SUB", "atm", null)]
    [InlineData("feederCode", "FXD-FDR", "btm", "FXD-MG")]              // as a microgrid member
    [InlineData("neighborhoodTransformerCode", "FXD-XFMR-2", "atm", "FXD-MG")]
    public async Task E13_a_behind_or_across_the_meter_asset_above_a_premise_is_422(string connectionMember, string connectionCode, string interconnection, string? microgrid)
    {
        var body = Connected(Battery("E13-ASSET"), connectionMember, connectionCode, interconnection);
        body["microgridCode"] = microgrid;

        await AssertRejectedAsync(body, HttpStatusCode.UnprocessableEntity, GridTopologyErrors.InterconnectionTypeNotAllowed);
    }

    // GT-07: FXD-MG is on FXD-FDR; FXD-FDR-2 and FXD-XFMR-OTHER are under FXD-SUB but not on that feeder.
    [Theory]
    [InlineData("premiseCode", "FXD-OTHER-HOME", "btm")]
    [InlineData("neighborhoodTransformerCode", "FXD-XFMR-OTHER", "ftm")]
    [InlineData("feederCode", "FXD-FDR-2", "ftm")]
    [InlineData("substationCode", "FXD-SUB", "ftm")]               // above the microgrid's feeder
    [InlineData("premiseCode", FixtureCodes.FixtureAPremise, "btm")] // another substation altogether
    public async Task E14_a_member_outside_its_feeder_microgrids_feeder_is_422(string connectionMember, string connectionCode, string interconnection)
    {
        var body = Connected(Battery("E14-MEMBER"), connectionMember, connectionCode, interconnection);
        body["microgridCode"] = "FXD-MG";

        await AssertRejectedAsync(body, HttpStatusCode.UnprocessableEntity, GridTopologyErrors.MicrogridMembershipInvalid);
    }

    [Theory]
    [InlineData("premiseCode", FixtureCodes.FixtureAPremise, "btm")]
    [InlineData("feederCode", "FXA-FDR", "ftm")]
    [InlineData("substationCode", "FXA-SUB", "ftm")]
    public async Task E14b_a_member_under_another_substation_than_its_substation_microgrid_is_422(string connectionMember, string connectionCode, string interconnection)
    {
        var body = Connected(Battery("E14B-MEMBER"), connectionMember, connectionCode, interconnection);
        body["microgridCode"] = "E-SUB-MG";

        await AssertRejectedAsync(body, HttpStatusCode.UnprocessableEntity, GridTopologyErrors.MicrogridMembershipInvalid,
            database => InsertSubstationMicrogridAsync(database, "E-SUB-MG", "FXD-SUB"));
    }

    [Theory]
    [InlineData(-1)]     // components missing
    [InlineData(0)]
    [InlineData(101)]
    public async Task E15_no_components_or_more_than_100_is_400(int count)
    {
        var body = Battery("E15-ASSET");
        if (count < 0)
            body.Remove("components");
        else
            body["components"] = Enumerable.Range(0, count).Select(_ => (object?)Component("bess", null, 1, 0.05, 0.1)).ToList();

        var problem = await AssertRejectedAsync(body, HttpStatusCode.BadRequest, GridTopologyErrors.AssetComponentsInvalid);
        Assert.Contains("components", Detail(problem), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("solar_pv", "fxa_battery_5kw_10kwh")]   // a battery product on a PV component
    [InlineData("bess", "fxa_pv_module_400w")]
    [InlineData("bess", "fxa_hybrid_inverter_7_6")]     // control-only equipment as a component
    public async Task E16_a_component_whose_profile_is_another_technology_or_control_only_is_422(string technology, string profile)
    {
        var body = Battery("E16-ASSET");
        body["components"] = new List<object?> { Component(technology, profile, 1, 5, technology == "bess" ? 10.0 : null) };

        await AssertRejectedAsync(body, HttpStatusCode.UnprocessableEntity, GridTopologyErrors.ComponentProfileMismatch);
    }

    [Theory]
    [InlineData("controlProfileCode")]
    [InlineData("hardwareProfileCode")]
    public async Task E16b_an_unknown_control_or_component_profile_is_422(string member)
    {
        var body = Battery("E16B-ASSET");
        if (member == "controlProfileCode")
            body["controlProfileCode"] = "no_such_profile";
        else
            body["components"] = new List<object?> { Component("bess", "no_such_profile", 1, 5, 10) };

        await AssertRejectedAsync(body, HttpStatusCode.UnprocessableEntity, GridTopologyErrors.HardwareProfileNotFound);
    }

    // E-17: 400 naming the field at fault (the problem's detail names the request member).
    [Theory]
    [InlineData("ratedPMinKw", 6.0, 5.0, 10.0, null)]       // p_min > p_max
    [InlineData("ratedKva", -8.0, 5.0, 5.0, null)]          // charging power above kVA
    [InlineData("ratedKva", -5.0, 8.0, 5.0, null)]          // discharging power above kVA
    [InlineData("ratedKva", 0.0, 0.0, 0.0, null)]           // kVA = 0
    [InlineData("ratedKva", 0.0, 0.0, -1.0, null)]          // kVA < 0
    [InlineData("exportLimitKw", -5.0, 5.0, 5.0, -0.1)]     // negative export limit
    public async Task E17_inconsistent_ratings_are_400_naming_the_field(string field, double pMin, double pMax, double kva, double? exportLimit)
    {
        var body = Battery("E17-ASSET");
        body["ratedPMinKw"] = pMin;
        body["ratedPMaxKw"] = pMax;
        body["ratedKva"] = kva;
        body["exportLimitKw"] = exportLimit;

        var problem = await AssertRejectedAsync(body, HttpStatusCode.BadRequest, GridTopologyErrors.AssetRatingsInvalid);
        Assert.Contains(field, Detail(problem), StringComparison.Ordinal);
    }

    [Fact]
    public async Task E17_several_inconsistent_ratings_are_each_named()
    {
        var body = Battery("E17-ASSET");
        body["ratedPMinKw"] = 3.0;      // above p_max
        body["ratedPMaxKw"] = 2.0;
        body["ratedKva"] = 5.0;
        body["exportLimitKw"] = -1.0;

        var problem = await AssertRejectedAsync(body, HttpStatusCode.BadRequest, GridTopologyErrors.AssetRatingsInvalid);
        Assert.Contains("ratedPMinKw", Detail(problem), StringComparison.Ordinal);
        Assert.Contains("exportLimitKw", Detail(problem), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    public async Task E17_a_unit_count_not_above_zero_is_400_naming_the_field(int unitCount)
    {
        var body = Battery("E17-ASSET");
        body["components"] = new List<object?> { Component("bess", null, unitCount, 5, 10) };

        var problem = await AssertRejectedAsync(body, HttpStatusCode.BadRequest, GridTopologyErrors.AssetComponentsInvalid);
        Assert.Contains("unitCount", Detail(problem), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ helpers

    private async Task<(TestDatabase Database, TopologyHostFactory Host)> StartAsync()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        return (database, new TopologyHostFactory(database.ConnectionString));
    }

    /// <summary>Posts <paramref name="body"/>, checks the sanitized problem, and that nothing was written. Returns the problem.</summary>
    private async Task<JsonElement> AssertRejectedAsync(Dictionary<string, object?> body, HttpStatusCode status, string code,
        Func<TestDatabase, Task>? arrange = null)
    {
        var (database, host) = await StartAsync();
        await using var _ = host;
        if (arrange is not null)
            await arrange(database);
        using var client = host.CreateClient();
        var before = await CountRowsAsync(database);

        var response = await PostAsync(client, Assets, body);

        var text = await response.Content.ReadAsStringAsync(Token);
        await ProblemAssertions.AssertSanitizedProblemAsync(response, status, code);
        Assert.Equal(before, await CountRowsAsync(database));
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static string Detail(JsonElement problem) =>
        problem.TryGetProperty("detail", out var detail) ? detail.GetString() ?? "" : "";

    /// <summary>The body connected at one node instead of fixture A's premise.</summary>
    private static Dictionary<string, object?> Connected(Dictionary<string, object?> body, string connectionMember, string connectionCode, string interconnection)
    {
        body.Remove("premiseCode");
        body[connectionMember] = connectionCode;
        body["interconnectionType"] = interconnection;
        return body;
    }

    private static Task<string> MicrogridOfAsync(TestDatabase database, string code) =>
        database.ScalarAsync<string>(
            $"SELECT m.microgrid_code FROM topology.assets a JOIN topology.microgrids m USING (microgrid_id) WHERE a.asset_code = '{code}'", Token);
}
