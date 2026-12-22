// Sample constants for ContractSurfaceTests (p1-s01h, H-03): which constants are listed with their values (V1), and
// which of them are error codes (a value of the form <Module>.<Code>). Read by reflection only.

namespace Rva.ArchitectureTests.ContractSurfaceSamples.Constants;

public static class SampleErrors
{
    public const string NotFound = "Sample.NotFound";
    public const string OtherModule = "Billing.Overdue";
    public const string Lookup = "substation";
    public const string TwoDots = "Sample.Not.Found";
    public const string Lowercase = "sample.notFound";
    public const string NoCode = "Sample.";
    public const int Limit = 1000;
    public const long Big = 5000000000;
    public const double Ratio = 0.5;
    public const bool Enabled = true;
    public static readonly string NotAConstant = "Sample.ReadOnly";
    internal const string Hidden = "Sample.Hidden";
}

public interface ISampleQueries
{
    const int MaxPageSize = 100;
}

internal static class InternalErrors
{
    public const string Code = "Sample.InternalOnly";
}
