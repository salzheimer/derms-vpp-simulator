using Rva.Modules.GridTopology.Contracts;
using Rva.Modules.GridTopology.Domain.Assets;
using Rva.SharedKernel.Results;

namespace Rva.Modules.GridTopology.Tests.Domain;

/// <summary>D8 and D9 in <see cref="Participation.Decide"/>, for every pair of states.</summary>
public class ParticipationTests
{
    private static readonly HashSet<(string, string)> D8 =
    [
        (Participation.NotEnrolled, Participation.Active),
        (Participation.Active, Participation.Suspended),
        (Participation.Suspended, Participation.Active),
        (Participation.Active, Participation.OptedOut),
        (Participation.Suspended, Participation.OptedOut),
        (Participation.OptedOut, Participation.Active),
    ];

    public static TheoryData<string, string> Pairs()
    {
        var data = new TheoryData<string, string>();
        foreach (var from in Participation.All)
            foreach (var to in Participation.All)
                data.Add(from, to);
        return data;
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void On_a_commissioned_asset_only_D8_changes_are_allowed(string from, string to)
    {
        var decision = Participation.Decide(AssetLifecycle.Commissioned, from, to);

        if (from == to)
            Assert.False(decision.Value);
        else if (D8.Contains((from, to)))
            Assert.True(decision.Value);
        else
            Assert.Equal((ErrorKind.Conflict, GridTopologyErrors.ParticipationTransitionNotAllowed), (decision.Error.Kind, decision.Error.Code));
    }

    [Theory]
    [InlineData(AssetLifecycle.Planned, Participation.Active)]
    [InlineData(AssetLifecycle.Installed, Participation.Active)]
    [InlineData(AssetLifecycle.Planned, Participation.Suspended)]   // also outside D8: the lifecycle is reported first
    public void Active_or_suspended_needs_a_commissioned_asset(string lifecycle, string to)
    {
        var decision = Participation.Decide(lifecycle, Participation.NotEnrolled, to);

        Assert.Equal((ErrorKind.Conflict, GridTopologyErrors.ParticipationLifecycleConflict), (decision.Error.Kind, decision.Error.Code));
    }

    [Fact]
    public void A_decommissioned_asset_accepts_no_change_but_a_repeat_is_still_a_no_op()
    {
        Assert.Equal(GridTopologyErrors.AssetIsDecommissioned,
            Participation.Decide(AssetLifecycle.Decommissioned, Participation.OptedOut, Participation.Active).Error.Code);
        Assert.False(Participation.Decide(AssetLifecycle.Decommissioned, Participation.OptedOut, Participation.OptedOut).Value);
    }
}
