namespace ItsyBIT.Gwt.Tests;

/// <summary>The packages stay free of any store (Marten, Wolverine, JasperFx and the like) and of any test framework.</summary>
public class PackageBoundaryTests
{
    [Fact]
    public void Decisions_references_nothing_but_the_runtime() =>
        typeof(Decision).Assembly.GetReferencedAssemblies().Select(a => a.Name!)
            .Where(n => !n.StartsWith("System") && n != "netstandard" && n != "mscorlib")
            .ShouldBeEmpty();

    [Fact]
    public void The_package_references_no_store_and_no_test_framework() =>
        typeof(Gwt).Assembly.GetReferencedAssemblies().Select(a => a.Name!)
            .Where(n => n.StartsWith("Marten") || n.StartsWith("Wolverine") || n.StartsWith("JasperFx") || n.StartsWith("xunit")
                        || n.StartsWith("ItsyBIT.EventStore") || n.StartsWith("Npgsql"))
            .ShouldBeEmpty();

    /// <summary>A process that finds an older copy first must still accept it: see the csproj.</summary>
    [Fact]
    public void Decisions_keeps_its_assembly_version() =>
        typeof(Decision).Assembly.GetName().Version.ShouldBe(new Version(0, 6, 0, 0));
}
