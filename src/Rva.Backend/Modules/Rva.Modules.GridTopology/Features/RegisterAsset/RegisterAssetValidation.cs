using System.Globalization;
using Rva.Modules.GridTopology.Contracts;
using Rva.Modules.GridTopology.Contracts.Snapshots;
using Rva.Modules.GridTopology.Persistence;
using Rva.SharedKernel.Results;

namespace Rva.Modules.GridTopology.Features.RegisterAsset;

/// <summary>
/// The checks on a registration that need no database: shape, lengths, ranges, and known codes from the fixed
/// interconnection list. Each Validation error names every member at fault, as the request spells it.
/// </summary>
/// <remarks>
/// Checked in this order; the first that fails is returned:
/// <list type="number">
/// <item><c>code</c>: 1 to 50 characters, not blank: <see cref="GridTopologyErrors.AssetCodeInvalid"/>.</item>
/// <item>Exactly one of <c>premiseCode</c>, <c>neighborhoodTransformerCode</c>, <c>feederCode</c>,
/// <c>substationCode</c>, not blank and at most 50 characters: <see cref="GridTopologyErrors.AssetConnectionInvalid"/>.</item>
/// <item><c>interconnectionType</c> one of btm, ftm, atm: <see cref="GridTopologyErrors.InterconnectionTypeUnknown"/>.</item>
/// <item>Ratings present and finite; <c>ratedPMinKw</c> not above <c>ratedPMaxKw</c>; <c>ratedKva</c> above 0 and not
/// below either power; <c>exportLimitKw</c> 0 or more: <see cref="GridTopologyErrors.AssetRatingsInvalid"/>.</item>
/// <item>1 to <see cref="MaxComponents"/> components, each with a technology type, a <c>unitCount</c> above 0, and
/// ratings that are 0 or more: <see cref="GridTopologyErrors.AssetComponentsInvalid"/>.</item>
/// <item><c>reason</c>, 1 to <see cref="UnitOfWork.MaxChangeReasonLength"/> characters:
/// <see cref="GridTopologyErrors.ChangeReasonInvalid"/>.</item>
/// </list>
/// </remarks>
internal static class RegisterAssetValidation
{
    /// <summary>Codes are VARCHAR(50) in every topology table.</summary>
    public const int MaxCodeLength = 50;

    /// <summary>The most components one asset may list (E-15).</summary>
    public const int MaxComponents = 100;

    public const string FrontOfMeter = "ftm";

    /// <summary>A registration that passed every check here, with its required members unwrapped.</summary>
    public sealed record Registration(
        string Code,
        Connection ConnectionPoint,
        string? MicrogridCode,
        string InterconnectionType,
        string? ControlProfileCode,
        double RatedPMinKw,
        double RatedPMaxKw,
        double RatedKva,
        double? ExportLimitKw,
        IReadOnlyList<Component> Components,
        string Reason);

    /// <summary>Where the asset connects: a <see cref="GridNodeLevels"/> level and the node's code.</summary>
    public sealed record Connection(string Level, string Member, string Code);

    public sealed record Component(string TechnologyType, string? HardwareProfileCode, int UnitCount, double? RatedKw, double? RatedKwh);

    public static Result<Registration> Validate(RegisterAssetRequest request)
    {
        var code = request.Code;
        if (string.IsNullOrWhiteSpace(code) || code.Length > MaxCodeLength)
            return Error.Validation(GridTopologyErrors.AssetCodeInvalid,
                $"code is required: 1 to {MaxCodeLength} characters, not blank.");

        var connection = ValidateConnection(request);
        if (connection.IsFailure)
            return connection.Error;

        var interconnection = request.InterconnectionType;
        var interconnections = LookupCatalog.KnownCodes[LookupTable.InterconnectionTypes];
        if (interconnection is null || !interconnections.Contains(interconnection, StringComparer.Ordinal))
            return Error.Validation(GridTopologyErrors.InterconnectionTypeUnknown,
                $"interconnectionType must be one of {string.Join(", ", interconnections)}.");

        var ratingFaults = RatingFaults(request);
        if (ratingFaults.Count > 0)
            return Error.Validation(GridTopologyErrors.AssetRatingsInvalid, string.Join(" ", ratingFaults));

        var components = ValidateComponents(request.Components);
        if (components.IsFailure)
            return components.Error;

        var reason = request.Reason;
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > UnitOfWork.MaxChangeReasonLength)
            return Error.Validation(GridTopologyErrors.ChangeReasonInvalid,
                $"A registration needs a reason of 1 to {UnitOfWork.MaxChangeReasonLength} characters.");

        return new Registration(code, connection.Value, request.MicrogridCode, interconnection, request.ControlProfileCode,
            request.RatedPMinKw!.Value, request.RatedPMaxKw!.Value, request.RatedKva!.Value, request.ExportLimitKw,
            components.Value, reason);
    }

    private static Result<Connection> ValidateConnection(RegisterAssetRequest request)
    {
        (string Level, string Member, string? Code)[] candidates =
        [
            (GridNodeLevels.Premise, "premiseCode", request.PremiseCode),
            (GridNodeLevels.NeighborhoodTransformer, "neighborhoodTransformerCode", request.NeighborhoodTransformerCode),
            (GridNodeLevels.Feeder, "feederCode", request.FeederCode),
            (GridNodeLevels.Substation, "substationCode", request.SubstationCode),
        ];
        var given = candidates.Where(c => c.Code is not null).ToList();
        if (given.Count != 1)
            return Error.Validation(GridTopologyErrors.AssetConnectionInvalid,
                "An asset needs exactly one connection point: premiseCode, neighborhoodTransformerCode, feederCode, or substationCode" +
                (given.Count == 0 ? "; none was given." : $"; {string.Join(", ", given.Select(c => c.Member))} were given."));

        var (level, member, nodeCode) = given[0];
        if (string.IsNullOrWhiteSpace(nodeCode) || nodeCode.Length > MaxCodeLength)
            return Error.Validation(GridTopologyErrors.AssetConnectionInvalid,
                $"{member} must be 1 to {MaxCodeLength} characters, not blank.");

        return new Connection(level, member, nodeCode);
    }

    private static List<string> RatingFaults(RegisterAssetRequest request)
    {
        var faults = new List<string>();
        var pMin = Rating(request.RatedPMinKw, "ratedPMinKw", required: true, faults);
        var pMax = Rating(request.RatedPMaxKw, "ratedPMaxKw", required: true, faults);
        var kva = Rating(request.RatedKva, "ratedKva", required: true, faults);
        var exportLimit = Rating(request.ExportLimitKw, "exportLimitKw", required: false, faults);

        if (pMin is { } min && pMax is { } max && min > max)
            faults.Add($"ratedPMinKw ({Number(min)}) is above ratedPMaxKw ({Number(max)}).");
        if (kva is { } rating)
        {
            var power = Math.Max(Math.Abs(pMin ?? 0), Math.Abs(pMax ?? 0));
            if (rating <= 0)
                faults.Add($"ratedKva ({Number(rating)}) must be above 0.");
            else if (power > rating)
                faults.Add($"ratedKva ({Number(rating)}) is below the asset's power ({Number(power)} kW at ratedPMinKw or ratedPMaxKw).");
        }
        if (exportLimit is < 0)
            faults.Add($"exportLimitKw ({Number(exportLimit.Value)}) must be 0 or more.");
        return faults;
    }

    /// <summary>The value when it is present and finite; otherwise null, with a fault when one applies.</summary>
    private static double? Rating(double? value, string member, bool required, List<string> faults)
    {
        if (value is not { } v)
        {
            if (required)
                faults.Add($"{member} is required.");
            return null;
        }
        if (!double.IsFinite(v))
        {
            faults.Add($"{member} must be a finite number.");
            return null;
        }
        return v;
    }

    private static Result<IReadOnlyList<Component>> ValidateComponents(IReadOnlyList<RegisterAssetRequest.Component?>? components)
    {
        if (components is null || components.Count == 0 || components.Count > MaxComponents)
            return Error.Validation(GridTopologyErrors.AssetComponentsInvalid,
                $"components must list 1 to {MaxComponents} components" +
                (components is null ? "; none was given." : $"; {components.Count} were given."));

        var faults = new List<string>();
        var valid = new List<Component>();
        for (var i = 0; i < components.Count; i++)
        {
            var at = $"components[{i}]";
            if (components[i] is not { } component)
            {
                faults.Add($"{at} is required.");
                continue;
            }
            var before = faults.Count;
            if (string.IsNullOrWhiteSpace(component.TechnologyType))
                faults.Add($"{at}.technologyType is required.");
            if (component.UnitCount is not > 0)
                faults.Add($"{at}.unitCount must be above 0.");
            NonNegative(component.RatedKw, $"{at}.ratedKw", faults);
            NonNegative(component.RatedKwh, $"{at}.ratedKwh", faults);
            if (faults.Count == before)
                valid.Add(new Component(component.TechnologyType!, component.HardwareProfileCode, component.UnitCount!.Value,
                    component.RatedKw, component.RatedKwh));
        }

        if (faults.Count > 0)
            return Error.Validation(GridTopologyErrors.AssetComponentsInvalid, string.Join(" ", faults));
        return Result.Success<IReadOnlyList<Component>>(valid);
    }

    private static void NonNegative(double? value, string member, List<string> faults)
    {
        if (value is { } v && (!double.IsFinite(v) || v < 0))
            faults.Add($"{member} must be a finite number, 0 or more.");
    }

    private static string Number(double value) => value.ToString(CultureInfo.InvariantCulture);
}
