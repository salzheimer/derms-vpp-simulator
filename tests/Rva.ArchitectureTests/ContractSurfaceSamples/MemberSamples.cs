// Sample types for ContractSurfaceTests (p1-s01h, H-02 and H-04): one of each shape the contract surface writer
// must list, plus non-public types and members it must leave out. Read by reflection only.
#pragma warning disable CS0067, CS0169, CS0414, CA1822, IDE0051, IDE0052

namespace Rva.ArchitectureTests.ContractSurfaceSamples.Members;

public enum Level
{
    Low,
    High = 5,
}

public interface IReader
{
    Task<IReadOnlyList<string?>> ReadAsync(string code, DateTimeOffset? asOf, CancellationToken cancellationToken = default);

    bool TryFind(string code, out int value);
}

public sealed record Reading(string Code, double? Value, IReadOnlyList<string?> Tags);

public readonly record struct Point(int X, int Y);

public struct Plain
{
    public int Count;
}

public class Box<T>
{
    public static int Created;

    public readonly string Name = "";

    private int hidden;

    public Box(T value) => Value = value;

    public T Value { get; }

    public T? Fallback { get; set; }

    public string Label { get; init; } = "";

    public string? Note { get; private set; }

    internal int InternalCount { get; set; }

    public TResult Map<TResult>(Func<T, TResult> map) => map(Value);

    public static Box<T> Create(T value, string? note = null, int size = 50, Level level = Level.High, bool strict = true, string unit = "kW") =>
        new(value);

    protected void ForInheritors() { }

    internal void ForTheAssembly() { }

    private void Hidden() { }
}

public sealed class Meter
{
    public event EventHandler<string>? Changed;

    public int this[string key] => 0;

    public static explicit operator long(Meter meter) => 0;

    public static Meter operator +(Meter left, Meter right) => left;
}

public abstract class Shape
{
    public abstract string Describe();
}

public static class Helpers
{
    public static string? Find(IReadOnlyDictionary<string, int?> counts, string key) => null;
}

public class Outer
{
    public class Inner
    {
        public int Depth { get; set; }
    }

    private class Secret
    {
        public int Value { get; set; }
    }
}

internal sealed class InternalType
{
    public int Value { get; set; }
}
