using Rva.Modules.GridTopology.Contracts;
using Rva.Modules.GridTopology.Domain.Assets;
using Rva.SharedKernel.Results;

namespace Rva.Modules.GridTopology.Tests.Domain;

/// <summary>D7 and D9 in <see cref="AssetLifecycle.Decide"/>: forward only, decommissioned is terminal, a command in effect is a no-op.</summary>
public class AssetLifecycleTests
{
    private static readonly DateOnly June1 = new(2024, 6, 1);
    private static readonly DateOnly Jan1 = new(2025, 1, 1);

    private static AssetLifecycle.State State(string lifecycle, string participation = Participation.NotEnrolled,
        DateOnly? inService = null, DateOnly? decommissioned = null) => new(lifecycle, participation, inService, decommissioned);

    [Theory]
    [InlineData(AssetLifecycle.Planned, AssetLifecycle.Installed)]
    [InlineData(AssetLifecycle.Planned, AssetLifecycle.Commissioned)]
    [InlineData(AssetLifecycle.Installed, AssetLifecycle.Commissioned)]
    [InlineData(AssetLifecycle.Installed, AssetLifecycle.Decommissioned)]
    [InlineData(AssetLifecycle.Commissioned, AssetLifecycle.Decommissioned)]
    public void Forward_changes_are_allowed(string from, string to)
    {
        var inService = from == AssetLifecycle.Commissioned ? June1 : (DateOnly?)null;
        var date = to is AssetLifecycle.Commissioned or AssetLifecycle.Decommissioned ? Jan1 : (DateOnly?)null;

        var next = AssetLifecycle.Decide(State(from, inService: inService), to, date);

        Assert.True(next.IsSuccess);
        Assert.Equal(to, next.Value!.Lifecycle);
    }

    [Fact]
    public void Commissioning_sets_the_in_service_date_and_decommissioning_keeps_it()
    {
        var commissioned = AssetLifecycle.Decide(State(AssetLifecycle.Installed), AssetLifecycle.Commissioned, June1).Value!;
        var decommissioned = AssetLifecycle.Decide(commissioned, AssetLifecycle.Decommissioned, Jan1).Value!;

        Assert.Equal(State(AssetLifecycle.Commissioned, inService: June1), commissioned);
        Assert.Equal(State(AssetLifecycle.Decommissioned, inService: June1, decommissioned: Jan1), decommissioned);
    }

    [Theory]
    [InlineData(AssetLifecycle.Commissioned, AssetLifecycle.Installed)]
    [InlineData(AssetLifecycle.Commissioned, AssetLifecycle.Planned)]
    [InlineData(AssetLifecycle.Installed, AssetLifecycle.Planned)]
    [InlineData(AssetLifecycle.Planned, AssetLifecycle.Decommissioned)]
    public void Backward_changes_and_decommissioning_a_planned_asset_are_conflicts(string from, string to) =>
        AssertError(AssetLifecycle.Decide(State(from, inService: from == AssetLifecycle.Commissioned ? June1 : null), to, Jan1),
            ErrorKind.Conflict, GridTopologyErrors.LifecycleTransitionNotAllowed);

    [Theory]
    [InlineData(AssetLifecycle.Planned)]
    [InlineData(AssetLifecycle.Installed)]
    public void The_state_already_in_effect_is_a_no_op(string state)
    {
        var next = AssetLifecycle.Decide(State(state), state, null);

        Assert.True(next.IsSuccess);
        Assert.Null(next.Value);
    }

    [Fact]
    public void Commissioning_again_with_the_same_date_is_a_no_op_and_with_another_date_a_conflict()
    {
        var current = State(AssetLifecycle.Commissioned, inService: June1);

        Assert.Null(AssetLifecycle.Decide(current, AssetLifecycle.Commissioned, June1).Value);
        AssertError(AssetLifecycle.Decide(current, AssetLifecycle.Commissioned, Jan1),
            ErrorKind.Conflict, GridTopologyErrors.LifecycleTransitionNotAllowed);
    }

    [Fact]
    public void A_decommissioned_asset_accepts_only_its_own_decommissioning_again()
    {
        var current = State(AssetLifecycle.Decommissioned, inService: June1, decommissioned: Jan1);

        Assert.Null(AssetLifecycle.Decide(current, AssetLifecycle.Decommissioned, Jan1).Value);
        AssertError(AssetLifecycle.Decide(current, AssetLifecycle.Decommissioned, June1), ErrorKind.Conflict, GridTopologyErrors.AssetIsDecommissioned);
        AssertError(AssetLifecycle.Decide(current, AssetLifecycle.Installed, null), ErrorKind.Conflict, GridTopologyErrors.AssetIsDecommissioned);
        AssertError(AssetLifecycle.Decide(current, AssetLifecycle.Planned, null), ErrorKind.Conflict, GridTopologyErrors.AssetIsDecommissioned);
    }

    [Theory]
    [InlineData(Participation.Active)]
    [InlineData(Participation.Suspended)]
    public void An_asset_in_a_program_cannot_be_decommissioned(string participation) =>
        AssertError(AssetLifecycle.Decide(State(AssetLifecycle.Commissioned, participation, June1), AssetLifecycle.Decommissioned, Jan1),
            ErrorKind.Conflict, GridTopologyErrors.ParticipationLifecycleConflict);

    [Fact]
    public void The_decommissioned_date_may_not_be_before_the_in_service_date()
    {
        var current = State(AssetLifecycle.Commissioned, Participation.OptedOut, June1);

        AssertError(AssetLifecycle.Decide(current, AssetLifecycle.Decommissioned, June1.AddDays(-1)),
            ErrorKind.Validation, GridTopologyErrors.DecommissionedDateInvalid);
        Assert.True(AssetLifecycle.Decide(current, AssetLifecycle.Decommissioned, June1).IsSuccess);
    }

    private static void AssertError<T>(Result<T> result, ErrorKind kind, string code) =>
        Assert.Equal((kind, code), (result.Error.Kind, result.Error.Code));
}
