namespace LorEvolve.Api.Tests;

/// <summary>A <see cref="FactAttribute"/> that reports as Skipped unless <c>LOREVOLVE_BENCH=1</c>.</summary>
public sealed class BenchFactAttribute : FactAttribute
{
    public BenchFactAttribute() => Skip = BenchGate.SkipReason;
}

/// <summary>A <see cref="TheoryAttribute"/> that reports as Skipped unless <c>LOREVOLVE_BENCH=1</c>.</summary>
public sealed class BenchTheoryAttribute : TheoryAttribute
{
    public BenchTheoryAttribute() => Skip = BenchGate.SkipReason;
}

internal static class BenchGate
{
    public static string? SkipReason =>
        Environment.GetEnvironmentVariable("LOREVOLVE_BENCH") == "1" ? null : "Benchmark: set LOREVOLVE_BENCH=1 to run.";
}
