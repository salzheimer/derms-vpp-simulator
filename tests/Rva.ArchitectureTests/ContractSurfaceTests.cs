using System.Globalization;
using System.Reflection;
using Rva.ArchitectureTests.ContractSurfaceSamples.Constants;
using Rva.ArchitectureTests.ContractSurfaceSamples.Members;
using Rva.ArchitectureTests.Support;
using Rva.Modules.GridTopology.Contracts;

namespace Rva.ArchitectureTests;

/// <summary>
/// The contract surface snapshot (plan p1-s01h, H-01..H-06): every <c>Rva.Modules.*.Contracts</c> assembly's public
/// surface, written as sorted text by <see cref="ContractSurface"/>, must match its approved file under
/// <c>tests/Rva.ArchitectureTests/Approved/</c>. A step that adds public surface updates the approved file in its spec
/// commit, so a human reviews the change; the <c>test-spec</c> check keeps it from changing afterwards.
/// </summary>
public class ContractSurfaceTests
{
    private const string MembersNamespace = "Rva.ArchitectureTests.ContractSurfaceSamples.Members";
    private const string ConstantsNamespace = "Rva.ArchitectureTests.ContractSurfaceSamples.Constants";

    private static string ApprovedDirectory =>
        Path.Combine(ProjectGraph.RepositoryRoot, "tests", "Rva.ArchitectureTests", "Approved");

    private static IReadOnlyList<Type> SampleTypes(string ns) =>
        typeof(ContractSurfaceTests).Assembly.GetTypes().Where(t => t.Namespace == ns).ToList();

    private static Assembly GridTopologyContracts => typeof(IGridTopologyQueries).Assembly;

    private static string Text(params string[] lines) => string.Join("\n", lines) + "\n";

    private static IReadOnlyList<string> Lines(string text) => text.Split('\n')[..^1];

    private static IReadOnlyList<string> ErrorCodes(string text) =>
        Lines(text).SkipWhile(l => l != "# Error codes").Skip(1).ToList();

    private static IReadOnlyList<string> SurfaceLines(string text) =>
        Lines(text).Skip(1).TakeWhile(l => l != "").ToList();

    // ---- H-01: each .Contracts assembly against its approved file ----

    [Fact]
    public void H01_each_contracts_assembly_matches_its_approved_file()
    {
        var actual = BackendAssemblies.Contracts.ToDictionary(a => a.GetName().Name!, ContractSurface.Write, StringComparer.Ordinal);
        var approved = Directory.EnumerateFiles(ApprovedDirectory, "*.txt")
            .ToDictionary(f => Path.GetFileName(f), f => File.ReadAllText(f).Replace("\r\n", "\n"), StringComparer.Ordinal);

        var problems = ContractSurface.Check(actual, approved);

        Assert.True(problems.Count == 0,
            "The public surface of a .Contracts assembly differs from tests/Rva.ArchitectureTests/Approved/. Public surface " +
            "is a review item (.ai/rules/agent-workflow.md, \"Review items\"): the test author updates the approved file " +
            "in the spec commit, for a human to review.\n" + string.Join("\n", problems));
    }

    [Fact]
    public void H01_matching_surface_has_no_problems()
    {
        var text = Text("# Rva.Modules.A.Contracts", "Rva.Modules.A.Contracts.IQueries interface", "", "# Error codes");

        var problems = ContractSurface.Check(
            new Dictionary<string, string> { ["Rva.Modules.A.Contracts"] = text },
            new Dictionary<string, string> { ["Rva.Modules.A.Contracts.txt"] = text });

        Assert.Empty(problems);
    }

    [Fact]
    public void H01_an_assembly_with_no_approved_file_fails()
    {
        var problems = ContractSurface.Check(
            new Dictionary<string, string> { ["Rva.Modules.A.Contracts"] = Text("# Rva.Modules.A.Contracts", "", "# Error codes") },
            new Dictionary<string, string>());

        var problem = Assert.Single(problems);
        Assert.Contains("Rva.Modules.A.Contracts.txt", problem);
    }

    [Fact]
    public void H01_an_approved_file_with_no_assembly_fails()
    {
        var problems = ContractSurface.Check(
            new Dictionary<string, string>(),
            new Dictionary<string, string> { ["Rva.Modules.Gone.Contracts.txt"] = Text("# Rva.Modules.Gone.Contracts", "", "# Error codes") });

        var problem = Assert.Single(problems);
        Assert.Contains("Rva.Modules.Gone.Contracts.txt", problem);
    }

    [Fact]
    public void H01_an_added_member_fails_naming_the_file_and_the_member()
    {
        // The shape of the acceptance check "adding a public member to IGridTopologyQueries fails H-01 naming that member".
        const string kept = "Rva.Modules.A.Contracts.IQueries.GetAssetAsync(long assetId) method System.Threading.Tasks.Task<string>";
        const string added = "Rva.Modules.A.Contracts.IQueries.GetFeederAsync(string code) method System.Threading.Tasks.Task<string>";
        var approved = Text("# Rva.Modules.A.Contracts", "Rva.Modules.A.Contracts.IQueries interface", kept, "", "# Error codes");
        var actual = Text("# Rva.Modules.A.Contracts", "Rva.Modules.A.Contracts.IQueries interface", kept, added, "", "# Error codes");

        var problems = ContractSurface.Check(
            new Dictionary<string, string> { ["Rva.Modules.A.Contracts"] = actual },
            new Dictionary<string, string> { ["Rva.Modules.A.Contracts.txt"] = approved });

        var problem = Assert.Single(problems);
        Assert.Contains("Rva.Modules.A.Contracts.txt", problem);
        Assert.Contains("+ " + added, problem.Split('\n'));
        Assert.DoesNotContain(problem.Split('\n'), l => l.EndsWith(kept, StringComparison.Ordinal));
    }

    // ---- H-02: writer, types and members ----

    [Fact]
    public void H02_public_types_and_members_are_listed_with_full_signatures_sorted()
    {
        const string P = MembersNamespace;
        var expected = Text(
            $"# Members",
            $"{P}.Box<T> class",
            $"{P}.Box<T>..ctor(T value)",
            $"{P}.Box<T>.Create(T value, string? note = null, int size = 50, {P}.Level level = {P}.Level.High, bool strict = true, string unit = \"kW\") static method {P}.Box<T>",
            $"{P}.Box<T>.Created static field int",
            $"{P}.Box<T>.Fallback property T? {{ get; set; }}",
            $"{P}.Box<T>.Label property string {{ get; init; }}",
            $"{P}.Box<T>.Map<TResult>(System.Func<T, TResult> map) method TResult",
            $"{P}.Box<T>.Name readonly field string",
            $"{P}.Box<T>.Note property string? {{ get; }}",
            $"{P}.Box<T>.Value property T {{ get; }}",
            $"{P}.Helpers static class",
            $"{P}.Helpers.Find(System.Collections.Generic.IReadOnlyDictionary<string, int?> counts, string key) static method string?",
            $"{P}.IReader interface",
            $"{P}.IReader.ReadAsync(string code, System.DateTimeOffset? asOf, System.Threading.CancellationToken cancellationToken = default) method System.Threading.Tasks.Task<System.Collections.Generic.IReadOnlyList<string?>>",
            $"{P}.IReader.TryFind(string code, out int value) method bool",
            $"{P}.Level enum",
            $"{P}.Level.High const {P}.Level = 5",
            $"{P}.Level.Low const {P}.Level = 0",
            $"{P}.Meter sealed class",
            $"{P}.Meter..ctor()",
            $"{P}.Meter.Changed event System.EventHandler<string>?",
            $"{P}.Meter.op_Addition({P}.Meter left, {P}.Meter right) static method {P}.Meter",
            $"{P}.Meter.op_Explicit({P}.Meter meter) static method long",
            $"{P}.Meter.this[string key] property int {{ get; }}",
            $"{P}.Outer class",
            $"{P}.Outer..ctor()",
            $"{P}.Outer.Inner class",
            $"{P}.Outer.Inner..ctor()",
            $"{P}.Outer.Inner.Depth property int {{ get; set; }}",
            $"{P}.Plain struct",
            $"{P}.Plain.Count field int",
            $"{P}.Point readonly record struct",
            $"{P}.Point..ctor(int X, int Y)",
            $"{P}.Point.X property int {{ get; init; }}",
            $"{P}.Point.Y property int {{ get; init; }}",
            $"{P}.Reading sealed record",
            $"{P}.Reading..ctor(string Code, double? Value, System.Collections.Generic.IReadOnlyList<string?> Tags)",
            $"{P}.Reading.Code property string {{ get; init; }}",
            $"{P}.Reading.Tags property System.Collections.Generic.IReadOnlyList<string?> {{ get; init; }}",
            $"{P}.Reading.Value property double? {{ get; init; }}",
            $"{P}.Shape abstract class",
            $"{P}.Shape.Describe() method string",
            $"",
            $"# Error codes");

        Assert.Equal(expected, ContractSurface.Write("Members", SampleTypes(MembersNamespace)));
    }

    [Fact]
    public void H02_non_public_and_compiler_generated_members_are_absent()
    {
        var text = ContractSurface.Write("Members", SampleTypes(MembersNamespace));

        string[] absent =
        [
            nameof(InternalType), "Secret", "hidden", "Hidden", "ForInheritors", "ForTheAssembly", "InternalCount",
            "<Clone>$", "Deconstruct", "EqualityContract", "PrintMembers", "Equals", "GetHashCode", "ToString",
            "op_Equality", "op_Inequality", "get_", "set_", "add_", "remove_", "value__",
        ];
        foreach (var name in absent)
            Assert.DoesNotContain(name, text, StringComparison.Ordinal);
    }

    // ---- H-03: writer, constants and error codes ----

    [Fact]
    public void H03_public_constants_are_listed_with_their_values_and_error_codes_listed_again()
    {
        const string P = ConstantsNamespace;
        var expected = Text(
            $"# Constants",
            $"{P}.ISampleQueries interface",
            $"{P}.ISampleQueries.MaxPageSize const int = 100",
            $"{P}.SampleErrors static class",
            $"{P}.SampleErrors.Big const long = 5000000000",
            $"{P}.SampleErrors.Enabled const bool = true",
            $"{P}.SampleErrors.Limit const int = 1000",
            $"{P}.SampleErrors.Lookup const string = \"substation\"",
            $"{P}.SampleErrors.Lowercase const string = \"sample.notFound\"",
            $"{P}.SampleErrors.NoCode const string = \"Sample.\"",
            $"{P}.SampleErrors.NotAConstant static readonly field string",
            $"{P}.SampleErrors.NotFound const string = \"Sample.NotFound\"",
            $"{P}.SampleErrors.OtherModule const string = \"Billing.Overdue\"",
            $"{P}.SampleErrors.Ratio const double = 0.5",
            $"{P}.SampleErrors.TwoDots const string = \"Sample.Not.Found\"",
            $"",
            $"# Error codes",
            $"Billing.Overdue",
            $"Sample.NotFound");

        Assert.Equal(expected, ContractSurface.Write("Constants", SampleTypes(ConstantsNamespace)));
    }

    [Fact]
    public void H03_only_module_dot_code_constants_are_error_codes()
    {
        var text = ContractSurface.Write("Constants", SampleTypes(ConstantsNamespace));

        // Lookup values ("substation"), other shapes, a non-constant field, and non-public constants are not error codes.
        Assert.Equal(new[] { SampleErrors.OtherModule, SampleErrors.NotFound }, ErrorCodes(text));
        Assert.DoesNotContain("Sample.InternalOnly", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Sample.Hidden", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Sample.ReadOnly", text, StringComparison.Ordinal);
    }

    [Fact]
    public void H03_every_GridTopology_error_code_is_listed_and_no_lookup_value_is()
    {
        var codes = ErrorCodes(ContractSurface.Write(GridTopologyContracts));

        var declared = typeof(GridTopologyErrors).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral)
            .Select(f => (string)f.GetRawConstantValue()!)
            .Order(StringComparer.Ordinal)
            .ToList();
        Assert.Equal(declared, codes);
        Assert.DoesNotContain(GridNodeLevels.Substation, codes);
        Assert.DoesNotContain(GridStates.Islanded, codes);
    }

    // ---- H-04: writer output is stable ----

    [Fact]
    public void H04_output_does_not_depend_on_the_order_of_the_types()
    {
        var types = SampleTypes(MembersNamespace).Concat(SampleTypes(ConstantsNamespace)).ToList();
        var reversed = Enumerable.Reverse(types).ToList();
        var random = new Random(1);
        var shuffled = types.OrderBy(_ => random.Next()).ToList();

        var first = ContractSurface.Write("Samples", types);

        Assert.Equal(first, ContractSurface.Write("Samples", reversed));
        Assert.Equal(first, ContractSurface.Write("Samples", shuffled));
    }

    [Fact]
    public void H04_two_runs_over_the_same_assembly_are_byte_identical()
    {
        var first = ContractSurface.Write(GridTopologyContracts);
        var second = ContractSurface.Write(GridTopologyContracts);

        Assert.Equal(first, second);
        Assert.DoesNotContain("\r", first, StringComparison.Ordinal);
        Assert.EndsWith("\n", first, StringComparison.Ordinal);
        Assert.Equal("# Rva.Modules.GridTopology.Contracts", Lines(first)[0]);
        var surface = SurfaceLines(first);
        Assert.Equal(surface.Order(StringComparer.Ordinal), surface);
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("tr-TR")]
    public void H04_output_does_not_depend_on_the_current_culture(string culture)
    {
        var types = SampleTypes(ConstantsNamespace).Concat(SampleTypes(MembersNamespace)).ToList();
        var original = CultureInfo.CurrentCulture;
        string invariant, other;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            invariant = ContractSurface.Write("Samples", types);
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            other = ContractSurface.Write("Samples", types);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }

        Assert.Equal(invariant, other);
        Assert.Contains("const double = 0.5", other, StringComparison.Ordinal);
    }

    // ---- H-05: a difference is reported ----

    [Fact]
    public void H05_diff_lists_only_the_removed_and_added_lines()
    {
        var approved = Text("# A", "h", "x", "y", "z", "", "# Error codes", "A.Gone");
        var actual = Text("# A", "h", "w", "z", "v", "", "# Error codes", "A.New");

        Assert.Equal(Text("- x", "- y", "- A.Gone", "+ w", "+ v", "+ A.New"), ContractSurface.Diff(approved, actual));
    }

    [Fact]
    public void H05_diff_of_identical_texts_is_empty()
    {
        var text = Text("# A", "h", "", "# Error codes", "A.Code");

        Assert.Equal("", ContractSurface.Diff(text, text));
    }

    // ---- H-06: .Contracts file names (V3) ----

    [Fact]
    public void H06_no_file_name_appears_in_more_than_one_contracts_project()
    {
        var filesByProject = ProjectGraph.Load()
            .Where(p => p.Kind == ProjectKind.Contracts)
            .ToDictionary(
                p => p.Name,
                p => (IReadOnlyList<string>)Directory.EnumerateFiles(p.Directory, "*", SearchOption.AllDirectories)
                    .Select(f => Path.GetRelativePath(ProjectGraph.RepositoryRoot, f).Replace('\\', '/'))
                    .Where(f => !f.Split('/').Any(s => s is "bin" or "obj"))
                    .ToList(),
                StringComparer.Ordinal);

        var problems = ContractSurface.DuplicateFileNames(filesByProject);

        Assert.True(problems.Count == 0,
            "A file name is used in more than one .Contracts project; the contracts check matches files by name (V3):\n" +
            string.Join("\n", problems));
    }

    [Fact]
    public void H06_a_file_name_in_two_contracts_projects_is_reported_with_both_projects()
    {
        var problems = ContractSurface.DuplicateFileNames(new Dictionary<string, IReadOnlyList<string>>
        {
            ["Rva.Modules.A.Contracts"] = ["src/Rva.Backend/Modules/Rva.Modules.A.Contracts/Errors.cs", "src/Rva.Backend/Modules/Rva.Modules.A.Contracts/Snapshots/Ref.cs"],
            ["Rva.Modules.B.Contracts"] = ["src/Rva.Backend/Modules/Rva.Modules.B.Contracts/Errors.cs", "src/Rva.Backend/Modules/Rva.Modules.B.Contracts/Other.cs"],
        });

        var problem = Assert.Single(problems);
        Assert.Contains("Errors.cs", problem);
        Assert.Contains("Rva.Modules.A.Contracts", problem);
        Assert.Contains("Rva.Modules.B.Contracts", problem);
        Assert.DoesNotContain("Ref.cs", problem);
    }

    [Fact]
    public void H06_unique_names_and_a_name_repeated_within_one_project_are_not_reported()
    {
        var problems = ContractSurface.DuplicateFileNames(new Dictionary<string, IReadOnlyList<string>>
        {
            ["Rva.Modules.A.Contracts"] = ["src/Rva.Backend/Modules/Rva.Modules.A.Contracts/Events/Ref.cs", "src/Rva.Backend/Modules/Rva.Modules.A.Contracts/Snapshots/Ref.cs"],
            ["Rva.Modules.B.Contracts"] = ["src/Rva.Backend/Modules/Rva.Modules.B.Contracts/Other.cs"],
        });

        Assert.Empty(problems);
    }
}
