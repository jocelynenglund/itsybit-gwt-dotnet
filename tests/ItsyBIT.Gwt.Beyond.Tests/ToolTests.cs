using System.Text.Json;
using ItsyBIT.Gwt.Beyond;

namespace ItsyBIT.Gwt.Beyond.Tests;

/// <summary>A copy of the fixture app in a temp folder, as a repo of its own.</summary>
public sealed class App : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("gwt-beyond-fixture-").FullName;
    public string Project => Path.Combine(Root, "Specs", "Specs.csproj");
    public string PlanFile => Path.Combine(Root, "plan.json");

    public App()
    {
        var from = Path.Combine(AppContext.BaseDirectory, "Fixture");
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(Root, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }
        Directory.CreateDirectory(Path.Combine(Root, ".git"));
        File.WriteAllText(Path.Combine(Root, "Directory.Build.props"),
            $"<Project><PropertyGroup><GwtLib>{AppContext.BaseDirectory}</GwtLib></PropertyGroup></Project>");
    }

    public (int Exit, string Out, string Error) Beyond(string? plan = null, params string[] more)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        var exit = Cli.Run(["--plan", plan ?? PlanFile, "--project", Project, .. more], output, error);
        return (exit, output.ToString(), error.ToString());
    }

    /// <summary>The plan without the scenario of that name.</summary>
    public string Without(string name)
    {
        var lines = File.ReadAllText(PlanFile);
        var file = Path.Combine(Root, "without.json");
        File.WriteAllText(file, lines.Replace($"\"{name}\"", $"\"{name} (gone)\""));
        return file;
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);
}

/// <summary>One run of the tool on the fixture, shared by the tests that read it.</summary>
public sealed class Ran : IDisposable
{
    public App App { get; } = new();
    public (int Exit, string Out, string Error) Json { get; }
    public JsonElement Report { get; }

    public Ran()
    {
        Json = App.Beyond(null, "--json");
        if (Json.Exit != 0) throw new InvalidOperationException(Json.Error);
        Report = JsonDocument.Parse(Json.Out).RootElement;
    }

    public List<string> Beyond() => Lines(Report);

    public static List<string> Lines(JsonElement report) => report.GetProperty("beyond").EnumerateArray()
        .Select(b => $"{b.GetProperty("kind").GetString()} {b.GetProperty("file").GetString()}:{b.GetProperty("line")} {b.GetProperty("code").GetString()}")
        .ToList();

    public void Dispose() => App.Dispose();
}

public class ReportTests(Ran ran) : IClassFixture<Ran>
{
    [Fact]
    public void Lists_what_no_planned_scenario_reaches() =>
        string.Join("\n", ran.Beyond()).ShouldBe(string.Join("\n",
        [
            "branch App/Chores.cs:16 c => c.Name == command.Name",
            "refusal App/Chores.cs:16 return Decision.Conflict(\"already there\");",
            "small App/Chores.cs:17 ? 5",                        // only the app's own test caps at five
            "branch App/Chores.cs:19 && note != \"-\"",
            "branch App/Chores.cs:19 ? note",
            "refusal App/Chores.cs:30 return Decision.NotFound(\"no such chore\");",
            "branch App/Chores.cs:32 1 => 1",
            "branch App/Chores.cs:32 5 => 10",
            "slice App/Chores.cs:39 the whole slice (RemoveSlice.Decide)",
            // no scenario names these slices
            "slice App/Swap.cs:10 the whole slice (SwapSlice.Decide)",
            "refusal App/Swap.cs:12 if (from == to) return Decision.Invalid(\"you can't swap with yourself\");",
            "refusal App/Swap.cs:15 : Decision.Conflict(\"nothing to swap\");",
            "slice App/Swap.cs:21 the whole slice (SwapList.Project)",
            "branch App/Views.cs:15 rows.RemoveAll(r => r.Name == removed.Name);",
            "branch App/Views.cs:22 return \"number \" + number;",
            "small App/Views.cs:23 : new()",
            "branch App/Views.cs:24 : c.Note ?? throw new InvalidOperationException(\"no note\")",
            "branch App/Views.cs:48 return ItsyBIT.Decisions.Decision.Nothing;",
            "branch App/Views.cs:49 return ItsyBIT.Decisions.Decision.Nothing;",
        ]));

    [Fact]
    public void Says_what_was_planned_and_how_it_went()
    {
        var plan = ran.Report.GetProperty("plan");
        plan.GetProperty("scenarios").GetInt32().ShouldBe(9);
        plan.GetProperty("matched").GetInt32().ShouldBe(8);
        plan.GetProperty("withoutTest").GetRawText().ShouldContain("Never written");
        plan.GetProperty("titleOnly").EnumerateArray().Single().GetProperty("testChapter").GetString().ShouldBe("Kids");

        var failed = ran.Report.GetProperty("failed").EnumerateArray()
            .Select(f => $"{f.GetProperty("title").GetString()}: {f.GetProperty("status").GetString()}");
        failed.ShouldBe(["Renaming a chore: pending", "Wrong on purpose: failed"]);

        // "A chore needs a name" is planned in Chores only: the one in Kids is another scenario
        var others = ran.Report.GetProperty("testsNotInPlan").EnumerateArray()
            .Select(t => $"{t.GetProperty("chapter").GetString()} › {t.GetProperty("title").GetString()}");
        others.ShouldBe([
            "Chores › Already there", "Chores › Done for one star", "Chores › Nine stars are five",
            "Chores › Removing a chore", "Kids › A chore needs a name",
        ]);
    }

    [Fact]
    public void Two_runs_print_the_same_bytes() => ran.App.Beyond(null, "--json").Out.ShouldBe(ran.Json.Out);

    // an expression tree can't hold a probe: said, not passed over
    [Fact]
    public void Says_where_it_could_not_look() =>
        ran.Json.Error.ShouldContain("not looked at (no probe fits): App/Views.cs:13");

    [Fact]
    public void Nothing_in_the_app_is_touched()
    {
        Directory.EnumerateDirectories(ran.App.Root, "obj", SearchOption.AllDirectories).ShouldBeEmpty();
        File.ReadAllText(Path.Combine(ran.App.Root, "Specs", "ChoreSpecs.cs")).ShouldNotContain("GwtBeyond");
    }

    [Fact]
    public void Removing_a_planned_scenario_brings_its_code_up()
    {
        var (exit, output, error) = ran.App.Beyond(ran.App.Without("A chore needs a name"), "--json");
        exit.ShouldBe(0, error);
        Ran.Lines(JsonDocument.Parse(output).RootElement).Except(ran.Beyond())
            .ShouldBe(["refusal App/Chores.cs:15 return Decision.Invalid(\"a chore needs a name\");"]);
    }

    [Fact]
    public void Prints_for_a_person_refusals_first()
    {
        var (exit, output, _) = ran.App.Beyond();
        exit.ShouldBe(0);
        output.ShouldStartWith("9 scenarios in the plan, 8 with a test, 1 without.\n");
        output.ShouldContain("+ 2 small fallbacks (?? null, : 0): --all shows them");
        output.ShouldNotContain("? 5");
        output.IndexOf("Refusals (4)").ShouldBeLessThan(output.IndexOf("Other branches ("));
    }
}

public class FailOnTests(Ran ran) : IClassFixture<Ran>
{
    [Fact]
    public void Stops_the_build_and_says_why_with_the_same_report()
    {
        var (exit, output, error) = ran.App.Beyond(null, "--json", "--fail-on", "refusals");
        exit.ShouldBe(1);
        error.ShouldContain("✖ gwt-beyond: --fail-on refusals: 4 refusals no planned scenario reaches\n");
        output.ShouldBe(ran.Json.Out);
    }

    [Theory]
    [InlineData(null, false, "")]
    [InlineData("refusals", false, "  ✖ A.cs:1  refusal")]
    [InlineData("all", false, "  ✖ A.cs:1  refusal|  ✖ A.cs:1  slice|  ✖ A.cs:1  branch")]
    [InlineData("refusals", true, "\u001b[31m  ✖ A.cs:1  refusal\u001b[39m")]
    public void What_stops_the_build_is_marked_as_a_failure_and_nothing_else_is(string? failOn, bool colour, string marked)
    {
        string[] kinds = ["refusal", "slice", "branch", "small"];
        var report = new Report(new PlanSummary(1, 1, [], []), [], [], [.. kinds.Select(k => new Unreached("A.cs", 1, k, k))]);
        string.Join('|', report.ToText(all: true, noSlice: 0, failOn, colour).Split('\n').Where(l => l.Contains('✖'))).ShouldBe(marked);
    }

    [Theory]
    [InlineData("refusals", "slice branch small", null)]
    [InlineData("all", "small", null)]
    [InlineData(null, "refusal", null)]
    [InlineData("refusals", "refusal small", "--fail-on refusals: 1 refusal no planned scenario reaches")]
    [InlineData("all", "slice", "--fail-on all: 1 piece of code no planned scenario reaches")]
    [InlineData("all", "refusal slice branch small", "--fail-on all: 3 pieces of code no planned scenario reaches")]
    public void Small_fallbacks_never_block(string? failOn, string kinds, string? why) =>
        new Report(new PlanSummary(1, 1, [], []), [], [], [.. kinds.Split(' ').Select(k => new Unreached("A.cs", 1, "x", k))]).Blocked(failOn).ShouldBe(why);

    [Theory]
    [InlineData("--fail-on", "refusal")]
    [InlineData("--fail-on", "")]
    [InlineData("--fail-on")]
    public void A_word_it_doesnt_know_is_exit_2_never_a_pass(params string[] args)
    {
        var (exit, output, error) = ran.App.Beyond(null, args);
        exit.ShouldBe(2);
        output.ShouldBeEmpty();
        error.ShouldContain("--fail-on");
    }
}

public class SeveralPlansTests(Ran ran) : IClassFixture<Ran>
{
    // a scenario two books have counts once, so the same plan twice is the same report
    [Fact]
    public void Plans_are_read_together()
    {
        var (exit, output, error) = ran.App.Beyond(null, "--json", "--plan", ran.App.Without("A chore needs a name"));
        exit.ShouldBe(0, error);
        var plan = JsonDocument.Parse(output).RootElement.GetProperty("plan");
        plan.GetProperty("scenarios").GetInt32().ShouldBe(10);   // the nine, and the one that was renamed
        plan.GetProperty("matched").GetInt32().ShouldBe(8);
    }

    [Fact]
    public void One_that_isnt_there_is_exit_2() =>
        ran.App.Beyond(null, "--plan", "missing.json").Exit.ShouldBe(2);
}

public class SliceFinderTests
{
    [Theory]
    [InlineData("static object Decide(Chore? state, Add c) => c;", 1)]
    [InlineData("static int Project(IReadOnlyList<object> history) => 0;", 1)]
    [InlineData("static int Project(object[] history) { return 0; }", 1)]
    [InlineData("static double Project(double x) => x;", 0)]
    [InlineData("object Decide(Add c) => c;", 0)]
    [InlineData("static int Count(IReadOnlyList<object> history) => 0;", 0)]
    public void Knows_a_slice_by_its_method(string member, int found) =>
        SliceFinder.In($"namespace N; class C {{ {member} }}", "C.cs").Count().ShouldBe(found);
}

public class WrongInputTests
{
    private static (int Exit, string Out, string Error) Run(string plan, string name = "plan.json")
    {
        using var app = new App();
        var file = Path.Combine(app.Root, name);
        File.WriteAllText(file, plan);
        return app.Beyond(file);
    }

    [Theory]
    [InlineData("""[{"type":"ModelNamed","data":{}}]""", "plan.json", "raw event list")]
    [InlineData("""{"events":[]}""", "Book.eventbook", "raw event list")]
    [InlineData("""{"hello":1}""", "plan.json", "no scenarios in the plan")]
    [InlineData("not json", "plan.json", "can't read the plan")]
    public void Refuses_and_runs_nothing(string plan, string name, string message)
    {
        var (exit, output, error) = Run(plan, name);
        exit.ShouldBe(2);
        output.ShouldBeEmpty();
        error.ShouldContain(message);
    }

    [Fact]
    public void No_planned_scenario_has_a_test()
    {
        var (exit, output, error) = Run("""[{"chapter":"X","title":"Nobody wrote this","given":[],"then":{"nothing":true}}]""");
        exit.ShouldBe(2);
        output.ShouldBeEmpty();
        error.ShouldContain("none of the plan's 1 scenarios has a test");
    }
}

public class CantRunTests
{
    [Fact]
    public void Tests_that_cant_be_built_list_nothing()
    {
        using var app = new App();
        File.AppendAllText(Path.Combine(app.Root, "App", "Chores.cs"), "this is not C#");
        var (exit, output, error) = app.Beyond();
        exit.ShouldBe(2);
        output.ShouldBeEmpty();
        error.ShouldContain("the tests can't be built");
        error.ShouldNotContain("/repo/");   // no temp paths
    }
}

public class StoppedTests
{
    /// <summary>The copy holds everything in the repo, local settings too, so it may not stay behind.</summary>
    [Theory]
    [InlineData("INT")]
    [InlineData("TERM")]
    public async Task Stopping_it_half_way_removes_the_copy(string signal)
    {
        if (OperatingSystem.IsWindows()) return;   // no kill command to send it with
        if (signal == "INT" && InterruptIsOff()) return;
        using var app = new App();
        var temp = Directory.CreateDirectory(Path.Combine(app.Root, ".vs")).FullName;   // a folder the tool doesn't copy
        var start = new System.Diagnostics.ProcessStartInfo("dotnet",
            [Path.Combine(AppContext.BaseDirectory, "gwt-beyond.dll"), "--plan", app.PlanFile, "--project", app.Project])
            { RedirectStandardOutput = true, RedirectStandardError = true };
        start.Environment["TMPDIR"] = temp;
        using var tool = System.Diagnostics.Process.Start(start)!;
        bool Copied() => Directory.EnumerateDirectories(temp, "gwt-beyond-*").Any(d => Directory.Exists(Path.Combine(d, "repo", "Specs", "obj")));
        for (var i = 0; i < 300 && !Copied() && !tool.HasExited; i++) await Task.Delay(100);
        Copied().ShouldBeTrue("the copy is there while it builds");

        System.Diagnostics.Process.Start("kill", ["-" + signal, tool.Id.ToString()]).WaitForExit();
        tool.WaitForExit(20_000).ShouldBeTrue();
        tool.ExitCode.ShouldNotBe(0);
        Directory.EnumerateDirectories(temp, "gwt-beyond-*").ShouldBeEmpty();
        System.Diagnostics.Process.GetProcesses().Count(p => CommandLine(p.Id).Contains(temp)).ShouldBe(0, "no build left running");
    }

    // A shell starts background jobs with SIGINT ignored, and every program they start inherits that
    private static bool InterruptIsOff() =>
        File.Exists("/proc/self/status") && File.ReadLines("/proc/self/status").FirstOrDefault(l => l.StartsWith("SigIgn:")) is { } line
        && (Convert.ToUInt64(line[7..].Trim(), 16) & 2) != 0;

    private static string CommandLine(int pid)
    {
        try { return File.ReadAllText($"/proc/{pid}/cmdline"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }
}

public class ProbeTests
{
    private static (SliceProbes Probes, int Count) Of(string body)
    {
        var next = 0;
        var probes = new SliceProbes($"class S {{ {body} }}", ref next);
        return (probes, next);
    }

    [Theory]
    [InlineData("int F(int x) => x switch { 1 => 2, _ => 3 };", "1 => 2|_ => 3")]
    [InlineData("string F(bool b) => b ? \"y\" : \"n\";", "? \"y\"|: \"n\"")]
    [InlineData("string F(string? s) => s ?? \"none\";", "?? \"none\"")]
    [InlineData("bool F(int a) => a > 0 && a < 9 || a == 100;", "|| a == 100|&& a < 9")]
    [InlineData("int F(int[] xs) => xs.Where(x => x > 1).Count();", "x => x > 1")]
    public void Every_arm_has_a_probe(string member, string arms) =>
        string.Join("|", Of(member).Probes.Probes.Where(p => !p.IsStatement).Select(p => p.Code).Where(c => !c.StartsWith(member[..3])))
            .ShouldBe(arms);

    [Fact]
    public void Probes_add_no_lines()
    {
        var (probes, _) = Of("void F(int x)\n{\n if (x > 0)\n  x--;\n else x = x > -9\n   ? 1 : 2;\n}");
        var written = probes.Instrument("H", []);
        written.Split('\n').Length.ShouldBe(probes.Source.Split('\n').Length);
        written.ShouldContain("global::H.Probe.H(");
    }

    [Fact]
    public void Web_wiring_is_told_apart_from_the_slice()
    {
        var (probes, _) = Of("""
            static void Map(RouteGroupBuilder g) => g.MapPost("/x", Handle);
            static object Handle(string id) => id;
            static async Task<IResult> Other(HttpContext http) => null!;
            static Decision Decide(IReadOnlyList<object> history) => null!;
            """);
        probes.Wiring([]).Select(n => ((Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax)n).Identifier.Text)
            .ShouldBe(["Map", "Handle", "Other"]);
    }

    [Fact]
    public void Constants_are_left_alone() =>
        Of("const int A = true ? 1 : 2; int B = A > 0 ? 1 : 2; void F(int x = true ? 1 : 2) { const int c = true ? 1 : 2; }")
            .Probes.Probes.Where(p => !p.IsStatement).ShouldBeEmpty();
}

public class PlanAndMatchingTests
{
    [Fact]
    public void Reads_a_build_book()
    {
        var plan = Plan.Parse("""{"app":"x","files":[{"file":"a","scenarios":[{"chapter":"C","title":"T","given":[],"then":{"events":[]}}]}]}""", "b.json");
        plan.ShouldBe([new Planned("C", "T")]);
    }

    [Fact]
    public void A_title_matches_alone_only_when_it_is_unique_on_both_sides()
    {
        var m = Matching.Match(
            [new("A", "one"), new("A", "two"), new("B", "two")],
            [new("Z", "One "), new("Z", "two")]);
        m.Matched.ShouldBe(1);
        m.TitleOnly.Single().TestChapter.ShouldBe("Z");
        m.WithoutTest.Select(p => p.Title).ShouldBe(["two", "two"]);
    }

    /// Event Book adds these endings when it reads a test export: they aren't part of the title.
    [Fact]
    public void A_name_Event_Book_added_an_ending_to_still_matches()
    {
        var m = Matching.Match(
            [new Planned("Chores", "The same again · records nothing"), new Planned("Chores", "Done and paid · then also Paid, Thanked")],
            [new Tested("Chores", "The same again"), new Tested("Chores", "Done and paid")]);
        Assert.Equal(2, m.Matched);
        Assert.Empty(m.WithoutTest);
        Assert.Empty(m.NotInPlan);
        Assert.Empty(m.TitleOnly);
    }
}
