namespace Rva.Modules.GridTopology.Integration.Tests.Infrastructure;

/// <summary>FI-8 and D18 tests: a clock that always reads <paramref name="utcNow"/>.</summary>
internal sealed class FixedTime(DateTimeOffset utcNow) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => utcNow;
}
