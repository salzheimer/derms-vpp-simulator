using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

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
    private const string ErrorCodesHeading = "# Error codes";

    private const BindingFlags DeclaredPublic =
        BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Regex ErrorCodePattern = new(@"^[A-Z][A-Za-z0-9]*\.[A-Za-z0-9]+$", RegexOptions.CultureInvariant);

    private static readonly Dictionary<Type, string> Keywords = new()
    {
        [typeof(bool)] = "bool", [typeof(byte)] = "byte", [typeof(sbyte)] = "sbyte", [typeof(char)] = "char",
        [typeof(short)] = "short", [typeof(ushort)] = "ushort", [typeof(int)] = "int", [typeof(uint)] = "uint",
        [typeof(long)] = "long", [typeof(ulong)] = "ulong", [typeof(float)] = "float", [typeof(double)] = "double",
        [typeof(decimal)] = "decimal", [typeof(string)] = "string", [typeof(object)] = "object", [typeof(void)] = "void",
        [typeof(nint)] = "nint", [typeof(nuint)] = "nuint",
    };

    /// <summary>The approved file for an assembly: <c>{assembly name}.txt</c>.</summary>
    public static string ApprovedFileName(string assemblyName) => assemblyName + ".txt";

    /// <summary>The surface of every exported type of <paramref name="assembly"/>, titled with its name.</summary>
    public static string Write(Assembly assembly) =>
        Write(assembly.GetName().Name!, assembly.GetExportedTypes());

    /// <summary>
    /// The surface of the visible types among <paramref name="types"/>, titled <paramref name="title"/>. The output does
    /// not depend on the order of <paramref name="types"/>, on reflection order, or on the current culture.
    /// </summary>
    public static string Write(string title, IEnumerable<Type> types)
    {
        var lines = new List<string>();
        var codes = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var type in types.Where(t => t.IsVisible).Distinct())
        {
            var name = TypeName(type, Nullability.Oblivious);
            lines.Add($"{name} {Kind(type)}");

            var accessors = type.GetProperties(DeclaredPublic).SelectMany(p => p.GetAccessors(nonPublic: true))
                .Concat(type.GetEvents(DeclaredPublic).SelectMany(e => new[] { e.AddMethod, e.RemoveMethod, e.RaiseMethod }))
                .OfType<MethodInfo>()
                .ToHashSet();

            foreach (var member in type.GetMembers(DeclaredPublic))
            {
                switch (member)
                {
                    case ConstructorInfo constructor when !constructor.IsStatic:
                        lines.Add($"{name}..ctor({Parameters(constructor)})");
                        break;

                    case MethodInfo method when !accessors.Contains(method) && !IsCompilerGenerated(method):
                        lines.Add($"{name}.{method.Name}{GenericParameters(method)}({Parameters(method)}) " +
                                  $"{Static(method.IsStatic)}method {TypeName(method.ReturnType, Nullability.Of(method.ReturnParameter))}");
                        break;

                    case FieldInfo field when field.IsSpecialName:
                        break;

                    case FieldInfo field when field.IsLiteral:
                        var value = field.GetRawConstantValue();
                        lines.Add($"{name}.{field.Name} const {TypeName(field.FieldType, Nullability.Of(field))} = {Literal(value)}");
                        if (value is string code && ErrorCodePattern.IsMatch(code))
                            codes.Add(code);
                        break;

                    case FieldInfo field:
                        lines.Add($"{name}.{field.Name} {Static(field.IsStatic)}{(field.IsInitOnly ? "readonly " : "")}field " +
                                  TypeName(field.FieldType, Nullability.Of(field)));
                        break;

                    case PropertyInfo property:
                        lines.Add(Property(name, property));
                        break;

                    case EventInfo @event:
                        lines.Add($"{name}.{@event.Name} {Static(@event.AddMethod?.IsStatic == true)}event " +
                                  TypeName(@event.EventHandlerType!, Nullability.Of(@event)));
                        break;
                }
            }
        }

        var text = new StringBuilder();
        text.Append("# ").Append(title).Append('\n');
        foreach (var line in lines.Order(StringComparer.Ordinal))
            text.Append(line).Append('\n');
        text.Append('\n').Append(ErrorCodesHeading).Append('\n');
        foreach (var code in codes)
            text.Append(code).Append('\n');
        return text.ToString();
    }

    /// <summary>
    /// The lines removed from <paramref name="approved"/> (<c>- {line}</c>, in approved order) and then the lines added
    /// in <paramref name="actual"/> (<c>+ {line}</c>, in actual order), one per line; empty when the texts have the
    /// same lines.
    /// </summary>
    public static string Diff(string approved, string actual)
    {
        var approvedLines = Lines(approved);
        var actualLines = Lines(actual);
        var approvedSet = approvedLines.ToHashSet(StringComparer.Ordinal);
        var actualSet = actualLines.ToHashSet(StringComparer.Ordinal);

        var diff = new StringBuilder();
        foreach (var line in approvedLines.Where(l => !actualSet.Contains(l)))
            diff.Append("- ").Append(line).Append('\n');
        foreach (var line in actualLines.Where(l => !approvedSet.Contains(l)))
            diff.Append("+ ").Append(line).Append('\n');
        return diff.ToString();
    }

    /// <summary>
    /// Compares each assembly's surface with its approved file. Returns one problem per assembly whose text differs
    /// (naming its approved file, with the <see cref="Diff"/>), per assembly with no approved file, and per approved
    /// file with no assembly; empty when everything matches.
    /// </summary>
    /// <param name="actualByAssembly">Surface text by assembly name, from <see cref="Write(Assembly)"/>.</param>
    /// <param name="approvedByFileName">Approved text by file name (<see cref="ApprovedFileName"/>).</param>
    public static IReadOnlyList<string> Check(
        IReadOnlyDictionary<string, string> actualByAssembly, IReadOnlyDictionary<string, string> approvedByFileName)
    {
        var problems = new List<string>();

        foreach (var (assembly, actual) in actualByAssembly.OrderBy(a => a.Key, StringComparer.Ordinal))
        {
            var file = ApprovedFileName(assembly);
            if (!approvedByFileName.TryGetValue(file, out var approved))
            {
                problems.Add($"{file}: {assembly} has no approved file; its current surface is:\n{actual.TrimEnd('\n')}");
                continue;
            }

            if (string.Equals(approved, actual, StringComparison.Ordinal))
                continue;

            var diff = Diff(approved, actual);
            problems.Add(diff.Length > 0
                ? $"{file}: the public surface of {assembly} differs from the approved file (- removed, + added):\n{diff.TrimEnd('\n')}"
                : $"{file}: the public surface of {assembly} has the approved lines, but in another order or repeated");
        }

        var expectedFiles = actualByAssembly.Keys.Select(ApprovedFileName).ToHashSet(StringComparer.Ordinal);
        problems.AddRange(approvedByFileName.Keys
            .Where(f => !expectedFiles.Contains(f))
            .Order(StringComparer.Ordinal)
            .Select(f => $"{f}: approved file with no .Contracts assembly; delete it, or restore the assembly"));

        return problems;
    }

    /// <summary>
    /// The file names that appear in more than one project (V3), one problem per name, naming every project and path
    /// that has it. A name repeated inside one project is not a problem. Names compare ordinally.
    /// </summary>
    /// <param name="filesByProject">Repo-relative file paths by project name.</param>
    public static IReadOnlyList<string> DuplicateFileNames(IReadOnlyDictionary<string, IReadOnlyList<string>> filesByProject) =>
        filesByProject
            .SelectMany(p => p.Value.Select(path => (Project: p.Key, Path: path, Name: FileName(path))))
            .GroupBy(f => f.Name, StringComparer.Ordinal)
            .Where(g => g.Select(f => f.Project).Distinct(StringComparer.Ordinal).Count() > 1)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"{g.Key}: in " + string.Join(", ", g
                .GroupBy(f => f.Project, StringComparer.Ordinal)
                .OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => $"{p.Key} ({string.Join(", ", p.Select(f => f.Path).Order(StringComparer.Ordinal))})")))
            .ToList();

    private static string FileName(string path) => path[(path.Replace('\\', '/').LastIndexOf('/') + 1)..];

    private static List<string> Lines(string text)
    {
        var lines = text.Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0)
            lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    private static string Static(bool isStatic) => isStatic ? "static " : "";

    private static bool IsCompilerGenerated(MemberInfo member) => member.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false);

    private static string Kind(Type type)
    {
        if (type.IsInterface) return "interface";
        if (type.IsEnum) return "enum";
        if (type.IsValueType)
        {
            var isReadOnly = type.GetCustomAttributes(inherit: false).Any(a => a.GetType().FullName == "System.Runtime.CompilerServices.IsReadOnlyAttribute");
            var isRecord = type.GetMethod("PrintMembers", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly) is { } print
                           && IsCompilerGenerated(print);
            return (isReadOnly ? "readonly " : "") + (isRecord ? "record struct" : "struct");
        }

        if (type.IsAbstract && type.IsSealed) return "static class";
        var noun = type.GetMethod("<Clone>$", BindingFlags.Public | BindingFlags.Instance) is not null ? "record" : "class";
        if (type.IsAbstract) return "abstract " + noun;
        if (type.IsSealed) return "sealed " + noun;
        return noun;
    }

    private static string Property(string typeName, PropertyInfo property)
    {
        var index = property.GetIndexParameters();
        var name = index.Length > 0 ? $"this[{string.Join(", ", index.Select(Parameter))}]" : property.Name;
        var getter = property.GetMethod is { IsPublic: true } ? property.GetMethod : null;
        var setter = property.SetMethod is { IsPublic: true } ? property.SetMethod : null;
        var isStatic = (getter ?? setter)?.IsStatic == true;

        var accessors = new List<string>();
        if (getter is not null) accessors.Add("get;");
        if (setter is not null)
            accessors.Add(setter.ReturnParameter.GetRequiredCustomModifiers().Any(m => m.FullName == "System.Runtime.CompilerServices.IsExternalInit") ? "init;" : "set;");

        return $"{typeName}.{name} {Static(isStatic)}property {TypeName(property.PropertyType, Nullability.Of(property))} {{ {string.Join(" ", accessors)} }}";
    }

    private static string GenericParameters(MethodInfo method) =>
        method.IsGenericMethodDefinition ? "<" + string.Join(", ", method.GetGenericArguments().Select(a => a.Name)) + ">" : "";

    private static string Parameters(MethodBase method) => string.Join(", ", method.GetParameters().Select(Parameter));

    private static string Parameter(ParameterInfo parameter)
    {
        var type = parameter.ParameterType;
        var modifier = !type.IsByRef ? "" : parameter.IsOut ? "out " : parameter.IsIn ? "in " : "ref ";
        var text = $"{modifier}{TypeName(type, Nullability.Of(parameter))} {parameter.Name}";
        return parameter.HasDefaultValue ? $"{text} = {DefaultValue(parameter)}" : text;
    }

    private static string DefaultValue(ParameterInfo parameter)
    {
        var type = parameter.ParameterType.IsByRef ? parameter.ParameterType.GetElementType()! : parameter.ParameterType;
        var value = parameter.DefaultValue;
        if (value is null or DBNull or Missing)
            return type.IsValueType && Nullable.GetUnderlyingType(type) is null ? "default" : "null";
        if (value.GetType().IsEnum)
            return Enum.GetName(value.GetType(), value) is { } member
                ? $"{TypeName(value.GetType(), Nullability.Oblivious)}.{member}"
                : Literal(Convert.ChangeType(value, Enum.GetUnderlyingType(value.GetType()), CultureInfo.InvariantCulture));
        return Literal(value);
    }

    private static string Literal(object? value) => value switch
    {
        null => "null",
        string s => "\"" + s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"",
        char c => "'" + (c is '\\' or '\'' ? "\\" + c : c.ToString()) + "'",
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
    };

    private static string TypeName(Type type, Nullability nullability)
    {
        var position = 0;
        return TypeName(type, nullability, ref position);
    }

    // Follows the compiler's encoding of NullableAttribute (docs: roslyn/docs/features/nullable-metadata.md): one byte
    // per reference type, array, and type parameter, in pre-order; none for a value type or Nullable<T> itself, whose
    // type arguments still take theirs. 2 = annotated (written as ?).
    private static string TypeName(Type type, Nullability nullability, ref int position)
    {
        if (type.IsByRef)
            return TypeName(type.GetElementType()!, nullability, ref position);

        if (type.IsGenericParameter)
            return type.Name + Mark(nullability.Next(ref position));

        if (Nullable.GetUnderlyingType(type) is { } underlying)
            return TypeName(underlying, nullability, ref position) + "?";

        var mark = type.IsValueType ? "" : Mark(nullability.Next(ref position));

        if (type.IsArray)
            return TypeName(type.GetElementType()!, nullability, ref position) + "[" + new string(',', type.GetArrayRank() - 1) + "]" + mark;

        if (Keywords.TryGetValue(type, out var keyword))
            return keyword + mark;

        var arguments = new Queue<string>();
        foreach (var argument in type.GetGenericArguments())
            arguments.Enqueue(TypeName(argument, nullability, ref position));
        return QualifiedName(type, arguments) + mark;
    }

    private static string Mark(byte flag) => flag == 2 ? "?" : "";

    /// <summary>The nullable annotations of one type reference: its NullableAttribute, or the nearest NullableContextAttribute.</summary>
    private sealed class Nullability(byte[] flags)
    {
        public static Nullability Oblivious { get; } = new([0]);

        public byte Next(ref int position) =>
            flags.Length == 1 ? flags[0] : position < flags.Length ? flags[position++] : (byte)0;

        public static Nullability Of(ParameterInfo parameter) => From(parameter.GetCustomAttributesData(), parameter.Member);

        public static Nullability Of(MemberInfo member) => From(member.GetCustomAttributesData(), member.DeclaringType);

        private static Nullability From(IList<CustomAttributeData> attributes, MemberInfo? context)
        {
            if (Flags(attributes, "System.Runtime.CompilerServices.NullableAttribute") is { } own)
                return new(own);
            for (var scope = context; scope is not null; scope = scope.DeclaringType)
            {
                if (Flags(scope.GetCustomAttributesData(), "System.Runtime.CompilerServices.NullableContextAttribute") is { } inherited)
                    return new(inherited);
            }
            return Oblivious;
        }

        private static byte[]? Flags(IList<CustomAttributeData> attributes, string name)
        {
            var attribute = attributes.FirstOrDefault(a => a.AttributeType.FullName == name);
            if (attribute is null || attribute.ConstructorArguments.Count != 1)
                return null;
            return attribute.ConstructorArguments[0].Value switch
            {
                byte single => [single],
                IReadOnlyCollection<CustomAttributeTypedArgument> many => many.Select(a => (byte)a.Value!).ToArray(),
                _ => null,
            };
        }
    }

    // Namespace, then each enclosing type, each taking its own generic arguments from the front of the queue.
    private static string QualifiedName(Type type, Queue<string> arguments)
    {
        var prefix = type.IsNested
            ? QualifiedName(type.DeclaringType!, arguments) + "."
            : string.IsNullOrEmpty(type.Namespace) ? "" : type.Namespace + ".";

        var name = type.Name;
        var tick = name.IndexOf('`', StringComparison.Ordinal);
        if (tick < 0)
            return prefix + name;

        var arity = int.Parse(name[(tick + 1)..], CultureInfo.InvariantCulture);
        var own = Enumerable.Range(0, arity).Select(_ => arguments.Dequeue());
        return prefix + name[..tick] + "<" + string.Join(", ", own) + ">";
    }
}
