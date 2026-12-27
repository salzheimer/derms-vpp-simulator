using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Rva.Modules.GridTopology.Contracts;
using Rva.Modules.GridTopology.Integration.Tests.Hosting;
using Rva.Modules.GridTopology.Integration.Tests.Infrastructure;
using Rva.Modules.GridTopology.Persistence;
using static Rva.Modules.GridTopology.Integration.Tests.Infrastructure.AssetWrites;

namespace Rva.Modules.GridTopology.Integration.Tests.Features;

/// <summary>
/// E-05, E-07 (lifecycle), E-19 to E-21, E-24 to E-26: <c>POST /api/topology/assets/{code}/lifecycle</c> through the
/// real host on fixtures A-D, with D7 (forward only), D9 (a command in effect is a no-op), and D18 (dates in the
/// utility time zone). Assets are arranged in SQL first. Every rejected request is problem+json with the module's code
/// and writes nothing.
/// </summary>
public class ChangeAssetLifecycleTests(PostgresContainerFixture postgres)
{
    private const string FieldReport = "field crew report";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // ------------------------------------------------------------------ E-05: success

    [Fact]
    public async Task E05_install_commission_decommission_each_writes_a_version_and_its_event_and_keeps_the_asset()
    {
        var (database, host) = await StartAsync();
        await using var _ = host;
        await InsertAssetAsync(database, "E05-ASSET", "planned", "not_enrolled");
        using var client = host.CreateClient();
        var since = await database.NowAsync(Token);
        var assetId = await AssetIdAsync(database, "E05-ASSET");

        var steps = new (object Body, string Reason, AssetState After, string EventType)[]
        {
            (LifecycleBody("installed", reason: "installer sign-off"), "installer sign-off",
                new AssetState("installed", "not_enrolled", null, null), "AssetUpdated.v1"),
            (LifecycleBody("commissioned", inServiceDate: "2025-03-01", reason: "permission to operate"), "permission to operate",
                new AssetState("commissioned", "not_enrolled", "2025-03-01", null), "AssetUpdated.v1"),
            (LifecycleBody("decommissioned", decommissionedDate: "2025-09-30", reason: "removed by customer"), "removed by customer",
                new AssetState("decommissioned", "not_enrolled", "2025-03-01", "2025-09-30"), "AssetDecommissioned.v1"),
        };

        for (var i = 0; i < steps.Length; i++)
        {
            var (body, reason, after, eventType) = steps[i];
            var response = await PostAsync(client, Lifecycle("E05-ASSET"), body);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(after, await StateAsync(database, "E05-ASSET"));
            Assert.Equal(i + 1L, await HistoryCountAsync(database, "E05-ASSET"));
            Assert.Equal(new HistoryEntry("UPDATE", SystemActor.Id, SystemActor.ActorType, reason), await LatestHistoryAsync(database, "E05-ASSET"));

            var events = await OutboxRowsAsync(database, assetId);
            Assert.Equal(i + 1, events.Count);
            var latest = events[^1];
            Assert.Equal(eventType, latest.EventType);
            Assert.Equal(after.Lifecycle, latest.Payload.GetProperty("lifecycleState").GetString());
            Assert.Equal("E05-ASSET", latest.Payload.GetProperty("assetCode").GetString());
            Assert.Equal(await AssetWrittenByAsync(database, "E05-ASSET"), latest.WrittenBy);
        }

        // The row is kept, and its code stays reserved (GT-10).
        Assert.Equal(1L, await AssetCountAsync(database, "E05-ASSET"));
        var reuse = await PostAsync(client, Assets, Battery("E05-ASSET", "FXD-HOME-04"));
        await ProblemAssertions.AssertSanitizedProblemAsync(reuse, HttpStatusCode.Conflict, GridTopologyErrors.DuplicateCode);
        Assert.Equal(3, await AssertEveryVersionHasItsEventAsync(database, since));
    }

    [Fact]
    public async Task E05_a_planned_asset_may_skip_straight_to_commissioned_and_an_installed_one_to_decommissioned()
    {
        var (database, host) = await StartAsync();
        await using var _ = host;
        await InsertAssetAsync(database, "E05-SKIP", "planned", "not_enrolled");
        await InsertAssetAsync(database, "E05-NEVER", "installed", "not_enrolled");
        using var client = host.CreateClient();
        var since = await database.NowAsync(Token);

        var commissioned = await PostAsync(client, Lifecycle("E05-SKIP"), LifecycleBody("commissioned", inServiceDate: "2025-03-01"));
        var decommissioned = await PostAsync(client, Lifecycle("E05-NEVER"), LifecycleBody("decommissioned", decommissionedDate: "2025-03-01"));

        Assert.Equal(HttpStatusCode.OK, commissioned.StatusCode);
        Assert.Equal(HttpStatusCode.OK, decommissioned.StatusCode);
        Assert.Equal(new AssetState("commissioned", "not_enrolled", "2025-03-01", null), await StateAsync(database, "E05-SKIP"));
        Assert.Equal(new AssetState("decommissioned", "not_enrolled", null, "2025-03-01"), await StateAsync(database, "E05-NEVER"));
        Assert.Equal(2, await AssertEveryVersionHasItsEventAsync(database, since));
    }

    // ------------------------------------------------------------------ E-07: a command already in effect (D9)

    [Theory]
    [InlineData(FixtureCodes.FixtureAAsset, "commissioned", "2024-06-01", null)]        // fixture A: commissioned 2024-06-01
    [InlineData("E07-RETIRED", "decommissioned", null, "2025-01-01")]
    [InlineData("E07-INSTALLED", "installed", null, null)]
    public async Task E07_repeating_the_lifecycle_already_in_effect_is_a_200_that_writes_nothing(string code, string state, string? inService, string? decommissioned)
    {
        var (database, host) = await StartAsync();
        await using var _ = host;
        await InsertAssetAsync(database, "E07-RETIRED", "decommissioned", "not_enrolled", "2024-06-01", "2025-01-01");
        await InsertAssetAsync(database, "E07-INSTALLED", "installed", "not_enrolled");
        using var client = host.CreateClient();
        var before = await CountRowsAsync(database);

        var response = await PostAsync(client, Lifecycle(code), LifecycleBody(state, inService, decommissioned));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(before, await CountRowsAsync(database));
    }

    // ------------------------------------------------------------------ E-19: in-service date (D18)

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("01/03/2025")]
    [InlineData("2025-02-30")]
    public async Task E19_commissioning_without_a_valid_in_service_date_is_400(string? inServiceDate) =>
        await AssertRejectedAsync(LifecycleBody("commissioned", inServiceDate: inServiceDate),
            HttpStatusCode.BadRequest, GridTopologyErrors.InServiceDateInvalid, "planned");

    // Today in the utility time zone is accepted and tomorrow is not, whatever the UTC date. Los Angeles in the
    // evening is a day behind UTC; Auckland just after midnight is a day ahead of it (2026-11-07: PST, NZDT).
    [Theory]
    [InlineData("America/Los_Angeles", "2026-11-08T07:30:00Z", "2026-11-07", true)]    // 23:30 local, UTC already 11-08
    [InlineData("America/Los_Angeles", "2026-11-08T07:30:00Z", "2026-11-08", false)]   // today in UTC, tomorrow locally
    [InlineData("America/Los_Angeles", "2026-11-07T08:05:00Z", "2026-11-07", true)]    // 00:05 local
    [InlineData("Pacific/Auckland", "2026-11-07T11:05:00Z", "2026-11-08", true)]       // 00:05 local, UTC still 11-07
    [InlineData("Pacific/Auckland", "2026-11-07T11:05:00Z", "2026-11-09", false)]
    public async Task E19_the_in_service_date_may_not_be_after_today_in_the_utility_time_zone(string zone, string utcNow, string inServiceDate, bool accepted)
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        await InsertAssetAsync(database, "E19-ASSET", "installed", "not_enrolled");
        await using var host = HostAt(database, zone, utcNow);
        using var client = host.CreateClient();
        var before = await CountRowsAsync(database);

        var response = await PostAsync(client, Lifecycle("E19-ASSET"), LifecycleBody("commissioned", inServiceDate: inServiceDate));

        if (accepted)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(new AssetState("commissioned", "not_enrolled", inServiceDate, null), await StateAsync(database, "E19-ASSET"));
        }
        else
        {
            await ProblemAssertions.AssertSanitizedProblemAsync(response, HttpStatusCode.BadRequest, GridTopologyErrors.InServiceDateInvalid);
            Assert.Equal(before, await CountRowsAsync(database));
        }
    }

    [Theory]
    [InlineData("America/Los_Angeles", "2026-11-08T07:30:00Z", "2026-11-07", true)]
    [InlineData("America/Los_Angeles", "2026-11-08T07:30:00Z", "2026-11-08", false)]
    [InlineData("Pacific/Auckland", "2026-11-07T11:05:00Z", "2026-11-08", true)]
    public async Task E19_the_decommissioned_date_may_not_be_after_today_in_the_utility_time_zone(string zone, string utcNow, string date, bool accepted)
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        await InsertAssetAsync(database, "E19-ASSET", "commissioned", "opted_out", "2024-06-01");
        await using var host = HostAt(database, zone, utcNow);
        using var client = host.CreateClient();
        var before = await CountRowsAsync(database);

        var response = await PostAsync(client, Lifecycle("E19-ASSET"), LifecycleBody("decommissioned", decommissionedDate: date));

        if (accepted)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        else
        {
            await ProblemAssertions.AssertSanitizedProblemAsync(response, HttpStatusCode.BadRequest, GridTopologyErrors.DecommissionedDateInvalid);
            Assert.Equal(before, await CountRowsAsync(database));
        }
    }

    // ------------------------------------------------------------------ E-20, E-21, E-24 to E-26: expected failures

    [Theory]
    [InlineData("active")]
    [InlineData("suspended")]
    public async Task E20_decommissioning_an_active_or_suspended_asset_is_409(string participation) =>
        await AssertRejectedAsync(LifecycleBody("decommissioned", decommissionedDate: "2025-09-30"),
            HttpStatusCode.Conflict, GridTopologyErrors.ParticipationLifecycleConflict, "commissioned", participation, "2024-06-01");

    [Theory]
    [InlineData("installed", null, null)]
    [InlineData("commissioned", "2025-02-01", null)]
    [InlineData("decommissioned", null, "2025-06-01")]    // a different date: a change, not the command in effect
    public async Task E21_any_lifecycle_change_to_a_decommissioned_asset_is_409(string state, string? inService, string? decommissioned) =>
        await AssertRejectedAsync(LifecycleBody(state, inService, decommissioned),
            HttpStatusCode.Conflict, GridTopologyErrors.AssetIsDecommissioned, "decommissioned", "not_enrolled", "2024-06-01", "2025-01-01");

    [Theory]
    [InlineData("2024-05-31")]    // before the in-service date 2024-06-01
    [InlineData(null)]
    [InlineData("not a date")]
    public async Task E24_decommissioning_without_a_valid_date_or_before_the_in_service_date_is_400(string? decommissionedDate) =>
        await AssertRejectedAsync(LifecycleBody("decommissioned", decommissionedDate: decommissionedDate),
            HttpStatusCode.BadRequest, GridTopologyErrors.DecommissionedDateInvalid, "commissioned", "not_enrolled", "2024-06-01");

    [Theory]
    [InlineData("commissioned", "2024-06-01", "installed")]
    [InlineData("commissioned", "2024-06-01", "planned")]
    [InlineData("installed", null, "planned")]
    [InlineData("planned", null, "decommissioned")]    // D7: a planned asset that was never built is a correction, not a decommission
    public async Task E25_a_backward_lifecycle_change_is_409(string from, string? inService, string to) =>
        await AssertRejectedAsync(LifecycleBody(to, decommissionedDate: to == "decommissioned" ? "2025-09-30" : null),
            HttpStatusCode.Conflict, GridTopologyErrors.LifecycleTransitionNotAllowed, from, "not_enrolled", inService);

    [Theory]
    [InlineData(null)]
    [InlineData("retired")]
    [InlineData("COMMISSIONED")]
    public async Task An_unknown_or_missing_lifecycle_state_is_400(string? state) =>
        await AssertRejectedAsync(LifecycleBody(state), HttpStatusCode.BadRequest, GridTopologyErrors.LifecycleStateUnknown, "installed");

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task A_lifecycle_change_without_a_reason_is_400(string? reason) =>
        await AssertRejectedAsync(LifecycleBody("installed", reason: reason), HttpStatusCode.BadRequest, GridTopologyErrors.ChangeReasonInvalid, "planned");

    [Fact]
    public async Task E26_an_unknown_asset_in_the_route_is_404()
    {
        var (database, host) = await StartAsync();
        await using var _ = host;
        using var client = host.CreateClient();
        var before = await CountRowsAsync(database);

        var response = await PostAsync(client, Lifecycle("NO-SUCH-ASSET"), LifecycleBody("installed"));

        await ProblemAssertions.AssertSanitizedProblemAsync(response, HttpStatusCode.NotFound, GridTopologyErrors.AssetNotFound);
        Assert.Equal(before, await CountRowsAsync(database));
    }

    // ------------------------------------------------------------------ helpers

    private async Task<(TestDatabase Database, TopologyHostFactory Host)> StartAsync()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        return (database, new TopologyHostFactory(database.ConnectionString));
    }

    /// <summary>The host with the utility time zone set to <paramref name="zone"/> and its clock fixed at <paramref name="utcNow"/> (FI-8).</summary>
    private static TopologyHostFactory HostAt(TestDatabase database, string zone, string utcNow) =>
        new(database.ConnectionString,
            new Dictionary<string, string?> { ["GridTopology:UtilityTimeZone"] = zone },
            services => services.AddSingleton<TimeProvider>(new FixedTime(DateTimeOffset.Parse(utcNow, System.Globalization.CultureInfo.InvariantCulture))));

    /// <summary>
    /// Arranges asset E-LC in SQL in the given state, posts <paramref name="body"/> to its lifecycle route, and checks
    /// the sanitized problem and that nothing was written.
    /// </summary>
    private async Task AssertRejectedAsync(object body, HttpStatusCode status, string code,
        string lifecycle, string participation = "not_enrolled", string? inServiceDate = null, string? decommissionedDate = null)
    {
        var (database, host) = await StartAsync();
        await using var _ = host;
        await InsertAssetAsync(database, "E-LC", lifecycle, participation, inServiceDate, decommissionedDate);
        using var client = host.CreateClient();
        var before = await CountRowsAsync(database);
        var state = await StateAsync(database, "E-LC");

        var response = await PostAsync(client, Lifecycle("E-LC"), body);

        await ProblemAssertions.AssertSanitizedProblemAsync(response, status, code);
        Assert.Equal(before, await CountRowsAsync(database));
        Assert.Equal(state, await StateAsync(database, "E-LC"));
    }
}
