using System.Reflection;

namespace Rva.ArchitectureTests.Support;

/// <summary>
/// The public surface of a <c>.Contracts</c> assembly as sorted text, compared with one approved file per assembly
/// under <c>tests/Rva.ArchitectureTests/Approved/</c> (plan <c>p1-s01h</c>). Pure functions, so ContractSurfaceTests
/// can prove each rule on small inputs, as ReferenceRulesTests does for the reference rules.
/// </summary>
/// <remarks>
/// The text, as pinned by ContractSurfaceTests (H-02..H-04) and the approved files:
/// <list type="bullet">
/// <item>Line 1 is <c># {assembly name}</c>. Then one line per public type and member, sorted ordinally. Then an empty
/// line, <c># Error codes</c>, and the error codes, sorted ordinally, one per line. Every line ends with <c>\n</c>.</item>
/// <item>Only visible types (public, and nested public in public) and their public, declared members are listed;
/// protected members are not. Methods marked <c>[CompilerGenerated]</c> (record equality, <c>ToString</c>,
/// <c>Deconstruct</c>, the clone method) and special-name fields (an enum's <c>value__</c>) are left out; property and
/// event accessors appear on their property's or event's line.</item>
/// <item>Type names are full C# names (<c>System.DateTimeOffset</c>, nested types joined with <c>.</c>, generic
/// arguments as <c>&lt;A, B&gt;</c>), with keyword aliases for the built-in types (<c>string</c>, <c>int</c>,
/// <c>bool</c>, <c>long</c>, <c>double</c>, <c>object</c>, <c>void</c>, ...). Nullable value types and annotated
/// reference types end in <c>?</c>, at every level of a generic argument.</item>
/// <item>Type: <c>{Type} {kind}</c>, kind one of <c>class</c>, <c>abstract class</c>, <c>sealed class</c>,
/// <c>static class</c>, <c>record</c>, <c>abstract record</c>, <c>sealed record</c>, <c>struct</c>,
/// <c>readonly struct</c>, <c>record struct</c>, <c>readonly record struct</c>, <c>interface</c>, <c>enum</c>.</item>
/// <item>Constant: <c>{Type}.{Name} const {type} = {value}</c>: strings quoted, numbers in the invariant culture,
/// <c>true</c>/<c>false</c>, an enum member as its underlying number.</item>
/// <item>Field: <c>{Type}.{Name} [static ][readonly ]field {type}</c>.</item>
/// <item>Property: <c>{Type}.{Name} [static ]property {type} { get; [set;|init;] }</c>, public accessors only. An
/// indexer is the property <c>{Type}.this[{parameters}]</c>.</item>
/// <item>Event: <c>{Type}.{Name} [static ]event {handler type}</c>; its accessors are not listed.</item>
/// <item>Constructor: <c>{Type}..ctor({parameters})</c>.</item>
/// <item>Method: <c>{Type}.{Name}[&lt;T, U&gt;]({parameters}) [static ]method {return type}</c>. A user-defined
/// operator or conversion is a method under its metadata name (<c>op_Addition</c>, <c>op_Explicit</c>).</item>
/// <item>Not in the text: generic constraints, base types and implemented interfaces, attributes, and the
/// <c>virtual</c>, <c>abstract</c>, and <c>params</c> modifiers.</item>
/// <item>Parameter: <c>[out |ref |in ]{type} {name}[ = {default}]</c>, joined with <c>, </c>; a default is written as
/// a constant is, <c>null</c>, <c>default</c> for a struct's default, or <c>{EnumType}.{Member}</c>.</item>
/// <item>An error code is a public constant string whose value matches <c>^[A-Z][A-Za-z0-9]*\.[A-Za-z0-9]+$</c>
/// (<c>&lt;Module&gt;.&lt;Code&gt;</c>, the pattern of <c>.agents/skills/verify/scripts/check-contract-changes.sh</c>).
/// It is listed once as a constant and once in the error codes.</item>
/// </list>
/// </remarks>
public static class ContractSurface
{
    /// <summary>The approved file for an assembly: <c>{assembly name}.txt</c>.</summary>
    public static string ApprovedFileName(string assemblyName) => assemblyName + ".txt";

    /// <summary>The surface of every exported type of <paramref name="assembly"/>, titled with its name.</summary>
    public static string Write(Assembly assembly) =>
        throw new NotImplementedException();

    /// <summary>
    /// The surface of the visible types among <paramref name="types"/>, titled <paramref name="title"/>. The output does
    /// not depend on the order of <paramref name="types"/>, on reflection order, or on the current culture.
    /// </summary>
    public static string Write(string title, IEnumerable<Type> types) =>
        throw new NotImplementedException();

    /// <summary>
    /// The lines removed from <paramref name="approved"/> (<c>- {line}</c>, in approved order) and then the lines added
    /// in <paramref name="actual"/> (<c>+ {line}</c>, in actual order), one per line; empty when the texts have the
    /// same lines.
    /// </summary>
    public static string Diff(string approved, string actual) =>
        throw new NotImplementedException();

    /// <summary>
    /// Compares each assembly's surface with its approved file. Returns one problem per assembly whose text differs
    /// (naming its approved file, with the <see cref="Diff"/>), per assembly with no approved file, and per approved
    /// file with no assembly; empty when everything matches.
    /// </summary>
    /// <param name="actualByAssembly">Surface text by assembly name, from <see cref="Write(Assembly)"/>.</param>
    /// <param name="approvedByFileName">Approved text by file name (<see cref="ApprovedFileName"/>).</param>
    public static IReadOnlyList<string> Check(
        IReadOnlyDictionary<string, string> actualByAssembly, IReadOnlyDictionary<string, string> approvedByFileName) =>
        throw new NotImplementedException();

    /// <summary>
    /// The file names that appear in more than one project (V3), one problem per name, naming every project and path
    /// that has it. A name repeated inside one project is not a problem. Names compare ordinally.
    /// </summary>
    /// <param name="filesByProject">Repo-relative file paths by project name.</param>
    public static IReadOnlyList<string> DuplicateFileNames(IReadOnlyDictionary<string, IReadOnlyList<string>> filesByProject) =>
        throw new NotImplementedException();
}
