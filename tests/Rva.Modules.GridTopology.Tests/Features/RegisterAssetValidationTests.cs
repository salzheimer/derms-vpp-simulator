using Rva.Modules.GridTopology.Contracts;
using Rva.Modules.GridTopology.Contracts.Snapshots;
using Rva.Modules.GridTopology.Features.RegisterAsset;
using Rva.SharedKernel.Results;
using Component = Rva.Modules.GridTopology.Features.RegisterAsset.RegisterAssetRequest.Component;

namespace Rva.Modules.GridTopology.Tests.Features;

/// <summary>The registration checks that run before the database (E-11, E-15, E-17, E-18), and their order.</summary>
public class RegisterAssetValidationTests
{
    private static RegisterAssetRequest Valid() => new(
        Code: "HOME-1", PremiseCode: "PREM-1", NeighborhoodTransformerCode: null, FeederCode: null, SubstationCode: null,
        MicrogridCode: null, InterconnectionType: "btm", ControlProfileCode: null,
        RatedPMinKw: -5, RatedPMaxKw: 5, RatedKva: 5, ExportLimitKw: null,
        Components: [new Component("bess", null, 1, 5, 10)], Reason: "enrolment form");

    [Fact]
    public void A_valid_registration_passes_with_its_connection_level()
    {
        var result = RegisterAssetValidation.Validate(Valid());

        Assert.True(result.IsSuccess);
        Assert.Equal(new RegisterAssetValidation.Connection(GridNodeLevels.Premise, "premiseCode", "PREM-1"), result.Value.ConnectionPoint);
    }

    [Fact]
    public void An_empty_request_is_an_invalid_code_first() =>
        AssertError(new RegisterAssetRequest(null, null, null, null, null, null, null, null, null, null, null, null, null, null),
            GridTopologyErrors.AssetCodeInvalid);

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void A_blank_code_is_invalid(string code) => AssertError(Valid() with { Code = code }, GridTopologyErrors.AssetCodeInvalid);

    [Fact]
    public void A_code_of_50_characters_passes_and_51_does_not()
    {
        Assert.True(RegisterAssetValidation.Validate(Valid() with { Code = new string('c', 50) }).IsSuccess);
        AssertError(Valid() with { Code = new string('c', 51) }, GridTopologyErrors.AssetCodeInvalid);
    }

    [Fact]
    public void Zero_or_two_connection_points_or_a_blank_or_long_one_are_invalid()
    {
        AssertError(Valid() with { PremiseCode = null }, GridTopologyErrors.AssetConnectionInvalid);
        AssertError(Valid() with { FeederCode = "FDR-1" }, GridTopologyErrors.AssetConnectionInvalid);
        AssertError(Valid() with { PremiseCode = " " }, GridTopologyErrors.AssetConnectionInvalid);
        AssertError(Valid() with { PremiseCode = new string('p', 51) }, GridTopologyErrors.AssetConnectionInvalid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("xtm")]
    [InlineData("BTM")]
    public void An_unknown_interconnection_type_is_invalid(string? interconnection) =>
        AssertError(Valid() with { InterconnectionType = interconnection }, GridTopologyErrors.InterconnectionTypeUnknown);

    [Theory]
    [InlineData(6.0, 5.0, 10.0, null, "ratedPMinKw")]
    [InlineData(-8.0, 5.0, 5.0, null, "ratedKva")]
    [InlineData(0.0, 0.0, 0.0, null, "ratedKva")]
    [InlineData(-5.0, 5.0, 5.0, -0.1, "exportLimitKw")]
    [InlineData(double.NaN, 5.0, 5.0, null, "ratedPMinKw")]
    [InlineData(-5.0, double.PositiveInfinity, 5.0, null, "ratedPMaxKw")]
    public void Inconsistent_ratings_name_the_field(double pMin, double pMax, double kva, double? exportLimit, string field)
    {
        var error = AssertError(Valid() with { RatedPMinKw = pMin, RatedPMaxKw = pMax, RatedKva = kva, ExportLimitKw = exportLimit },
            GridTopologyErrors.AssetRatingsInvalid);
        Assert.Contains(field, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_ratings_are_each_named()
    {
        var error = AssertError(Valid() with { RatedPMinKw = null, RatedKva = null }, GridTopologyErrors.AssetRatingsInvalid);

        Assert.Contains("ratedPMinKw", error.Message, StringComparison.Ordinal);
        Assert.Contains("ratedKva", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Sign_conventions_are_all_accepted()
    {
        Assert.True(RegisterAssetValidation.Validate(Valid() with { RatedPMinKw = 0, RatedPMaxKw = 5 }).IsSuccess);        // PV only
        Assert.True(RegisterAssetValidation.Validate(Valid() with { RatedPMinKw = -11.5, RatedPMaxKw = 0, RatedKva = 11.5 }).IsSuccess);   // EVSE
        Assert.True(RegisterAssetValidation.Validate(Valid() with { ExportLimitKw = 0 }).IsSuccess);   // non-export
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void No_components_or_more_than_100_are_invalid(int count)
    {
        var components = Enumerable.Range(0, count).Select(_ => new Component("bess", null, 1, 1, 1)).ToList();

        var error = AssertError(Valid() with { Components = components }, GridTopologyErrors.AssetComponentsInvalid);
        Assert.Contains("components", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void One_hundred_components_pass() =>
        Assert.True(RegisterAssetValidation.Validate(Valid() with
        {
            Components = Enumerable.Range(0, 100).Select(_ => new Component("bess", null, 1, 1, 1)).ToList(),
        }).IsSuccess);

    [Theory]
    [InlineData(null, 1, 5.0, 10.0, "technologyType")]
    [InlineData("bess", 0, 5.0, 10.0, "unitCount")]
    [InlineData("bess", null, 5.0, 10.0, "unitCount")]
    [InlineData("bess", 1, -1.0, 10.0, "ratedKw")]
    [InlineData("bess", 1, 5.0, -0.5, "ratedKwh")]
    public void A_component_fault_names_the_field(string? technology, int? unitCount, double? ratedKw, double? ratedKwh, string field)
    {
        var error = AssertError(Valid() with { Components = [new Component(technology, null, unitCount, ratedKw, ratedKwh)] },
            GridTopologyErrors.AssetComponentsInvalid);
        Assert.Contains($"components[0].{field}", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void A_registration_needs_a_reason(string? reason) =>
        AssertError(Valid() with { Reason = reason }, GridTopologyErrors.ChangeReasonInvalid);

    private static Error AssertError(RegisterAssetRequest request, string code)
    {
        var result = RegisterAssetValidation.Validate(request);
        Assert.True(result.IsFailure);
        Assert.Equal((ErrorKind.Validation, code), (result.Error.Kind, result.Error.Code));
        return result.Error;
    }
}
