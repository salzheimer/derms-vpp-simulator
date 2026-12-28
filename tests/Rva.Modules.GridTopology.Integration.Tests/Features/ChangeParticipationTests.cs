using System.Net;
using Rva.Modules.GridTopology.Contracts;
using Rva.Modules.GridTopology.Integration.Tests.Hosting;
using Rva.Modules.GridTopology.Integration.Tests.Infrastructure;
using Rva.Modules.GridTopology.Persistence;
using static Rva.Modules.GridTopology.Integration.Tests.Infrastructure.AssetWrites;

namespace Rva.Modules.GridTopology.Integration.Tests.Features;

/// <summary>
/// E-06, E-07 (participation), E-21 (participation), E-22, E-23, E-26: <c>POST /api/topology/assets/{code}/participation</c>
/// through the real host on fixtures A-D, with D8 (the allowed transitions; active and suspended need a commissioned
/// asset) and D9. Assets are arranged in SQL first. Every rejected request is problem+json with the module's code and
/// writes nothing.
/// </summary>
public class ChangeParticipationTests(PostgresContainerFixture postgres)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // ------------------------------------------------------------------ E-06: every D8 transition

    [Fact]
    public async Task E06_every_D8_transition_writes_a_version_with_its_reason_and_one_event()
    {
        var (database, host) = await StartAsync();
        await using var _ = host;
        await InsertAssetAsync(database, "E06-ASSET", "commissioned", "not_enrolled", "2024-06-01");
        using var client = host.CreateClient();
        var since = await database.NowAsync(Token);
        var assetId = await AssetIdAsync(database, "E06-ASSET");

        // not_enrolled -> active -> suspended -> active -> opted_out -> active -> suspended -> opted_out:
        // every transition D8 allows, at least once.
        string[] path = ["active", "suspended", "active", "opted_out", "active", "suspended", "opted_out"];
        for (var i = 0; i < path.Length; i++)
        {
            var reason = $"E-06 step {i + 1}: to {path[i]}";
            var response = await PostAsync(client, Participation("E06-ASSET"), ParticipationBody(path[i], reason));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(new AssetState("commissioned", path[i], "2024-06-01", null), await StateAsync(database, "E06-ASSET"));
            Assert.Equal(i + 1L, await HistoryCountAsync(database, "E06-ASSET"));
            Assert.Equal(new HistoryEntry("UPDATE", SystemActor.Id, SystemActor.ActorType, reason), await LatestHistoryAsync(database, "E06-ASSET"));

            var events = await OutboxRowsAsync(database, assetId);
            Assert.Equal(i + 1, events.Count);
            Assert.Equal("AssetUpdated.v1", events[^1].EventType);
            Assert.Equal(path[i], events[^1].Payload.GetProperty("participationState").GetString());
            Assert.Equal("commissioned", events[^1].Payload.GetProperty("lifecycleState").GetString());
        }

        Assert.Equal(path.Length, await AssertEveryVersionHasItsEventAsync(database, since));
    }

    // D8 allows only the transitions above; any other is a Conflict (an illegal state transition).
    [Theory]
    [InlineData("not_enrolled", "suspended")]
    [InlineData("not_enrolled", "opted_out")]
    [InlineData("active", "not_enrolled")]
    [InlineData("suspended", "not_enrolled")]
    [InlineData("opted_out", "suspended")]
    [InlineData("opted_out", "not_enrolled")]
    public async Task A_participation_change_D8_does_not_allow_is_409(string from, string to) =>
        await AssertRejectedAsync(ParticipationBody(to, "program operations"),
            HttpStatusCode.Conflict, GridTopologyErrors.ParticipationTransitionNotAllowed, "commissioned", from, "2024-06-01");

    // ------------------------------------------------------------------ E-07: a command already in effect (D9)

    [Theory]
    [InlineData(FixtureCodes.FixtureAAsset, "active")]     // fixture A is commissioned and active
    [InlineData("E07-SUSPENDED", "suspended")]
    [InlineData("E07-PLANNED", "not_enrolled")]
    public async Task E07_repeating_the_participation_already_in_effect_is_a_200_that_writes_nothing(string code, string state)
    {
        var (database, host) = await StartAsync();
        await using var _ = host;
        await InsertAssetAsync(database, "E07-SUSPENDED", "commissioned", "suspended", "2024-06-01");
        await InsertAssetAsync(database, "E07-PLANNED", "planned", "not_enrolled");
        using var client = host.CreateClient();
        var before = await CountRowsAsync(database);

        var response = await PostAsync(client, Participation(code), ParticipationBody(state, "retry"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(before, await CountRowsAsync(database));
    }

    // ------------------------------------------------------------------ E-21 to E-23, E-26: expected failures

    [Theory]
    [InlineData("not_enrolled", "active")]
    [InlineData("opted_out", "active")]
    public async Task E21_a_participation_change_to_a_decommissioned_asset_is_409(string from, string to) =>
        await AssertRejectedAsync(ParticipationBody(to, "program operations"),
            HttpStatusCode.Conflict, GridTopologyErrors.AssetIsDecommissioned, "decommissioned", from, "2024-06-01", "2025-01-01");

    // GT-16: active and suspended need a commissioned asset. not_enrolled -> suspended is also outside D8; the
    // lifecycle requirement is reported first.
    [Theory]
    [InlineData("planned", "active")]
    [InlineData("installed", "active")]
    [InlineData("planned", "suspended")]
    [InlineData("installed", "suspended")]
    public async Task E22_active_or_suspended_participation_on_a_non_commissioned_asset_is_409(string lifecycle, string to) =>
        await AssertRejectedAsync(ParticipationBody(to, "program operations"),
            HttpStatusCode.Conflict, GridTopologyErrors.ParticipationLifecycleConflict, lifecycle, "not_enrolled");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task E23_suspending_without_a_reason_is_400(string? reason) =>
        await AssertRejectedAsync(ParticipationBody("suspended", reason),
            HttpStatusCode.BadRequest, GridTopologyErrors.ChangeReasonInvalid, "commissioned", "active", "2024-06-01");

    [Theory]
    [InlineData(null)]
    [InlineData("paused")]
    [InlineData("Active")]
    public async Task An_unknown_or_missing_participation_state_is_400(string? state) =>
        await AssertRejectedAsync(ParticipationBody(state, "program operations"),
            HttpStatusCode.BadRequest, GridTopologyErrors.ParticipationStateUnknown, "commissioned", "active", "2024-06-01");

    [Fact]
    public async Task E26_an_unknown_asset_in_the_route_is_404()
    {
        var (database, host) = await StartAsync();
        await using var _ = host;
        using var client = host.CreateClient();
        var before = await CountRowsAsync(database);

        var response = await PostAsync(client, Participation("NO-SUCH-ASSET"), ParticipationBody("active", "program operations"));

        await ProblemAssertions.AssertSanitizedProblemAsync(response, HttpStatusCode.NotFound, GridTopologyErrors.AssetNotFound);
        Assert.Equal(before, await CountRowsAsync(database));
    }

    // ------------------------------------------------------------------ helpers

    private async Task<(TestDatabase Database, TopologyHostFactory Host)> StartAsync()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        return (database, new TopologyHostFactory(database.ConnectionString));
    }

    /// <summary>
    /// Arranges asset E-PART in SQL in the given state, posts <paramref name="body"/> to its participation route, and
    /// checks the sanitized problem and that nothing was written.
    /// </summary>
    private async Task AssertRejectedAsync(object body, HttpStatusCode status, string code,
        string lifecycle, string participation, string? inServiceDate = null, string? decommissionedDate = null)
    {
        var (database, host) = await StartAsync();
        await using var _ = host;
        await InsertAssetAsync(database, "E-PART", lifecycle, participation, inServiceDate, decommissionedDate);
        using var client = host.CreateClient();
        var before = await CountRowsAsync(database);
        var state = await StateAsync(database, "E-PART");

        var response = await PostAsync(client, Participation("E-PART"), body);

        await ProblemAssertions.AssertSanitizedProblemAsync(response, status, code);
        Assert.Equal(before, await CountRowsAsync(database));
        Assert.Equal(state, await StateAsync(database, "E-PART"));
    }
}
