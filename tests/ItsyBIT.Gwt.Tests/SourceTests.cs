using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

namespace ItsyBIT.Gwt.Tests;

/// <summary>
/// Each exported scenario says where it comes from: <c>spec</c> (the spec's file, repo-relative,
/// and line) and <c>slice</c> (the method the When / ThenView delegate calls, with its file and
/// line from the PDB). One Fact, because the export file is per source file and shared.
/// </summary>
public class SourceTests
{
    private static readonly HistoryChapter Chores = new("Chores");
    private static readonly DateOnly Today = new(2026, 10, 24);
    private static readonly ChoreCreated Dishes = new("c-1", "Dishes", Cadence.Weekly);

    private const string Specs = "tests/ItsyBIT.Gwt.Tests/SourceTests.cs";
    private const string FixturesFile = "tests/ItsyBIT.Gwt.Tests/Fixtures.cs";

    // A helper in the spec itself, passed as a method group (the README's style).
    private static Decision Claim(IReadOnlyList<object> history, ClaimChore cmd) => ClaimChoreSlice.Decide(history, cmd, Today);

    [Fact]
    public void Each_scenario_names_its_spec_and_its_slice()
    {
        var lines = new Dictionary<string, int>();

        lines["lambda"] = Here(); Chores.Scenario("A lambda calling Decide with extra args")
            .Given(Dishes)
            .When("Claim Chore", new ClaimChore("c-1", "Nova"), (h, c) => ClaimChoreSlice.Decide(h, c, Today))
            .Then(new ChoreClaimed("c-1", "Nova", Today));

        lines["group"] = Here(); Chores.Scenario("A method group")
            .When("Create Chore", new CreateChore("c-2", "Bins", Cadence.Daily), CreateChoreSlice.Decide)
            .Then(new ChoreCreated("c-2", "Bins", Cadence.Daily));

        lines["helper"] = Here(); Chores.Scenario("A helper in the spec")
            .Given(Dishes)
            .When("Claim Chore", new ClaimChore("c-1", "Nils"), Claim)
            .Then(new ChoreClaimed("c-1", "Nils", Today));

        lines["nested"] = Here(); Chores.Scenario("A nested lambda")
            .Given(Dishes)
            .When("Claim Chore", h => Run(() => ClaimChoreSlice.Decide(h, new ClaimChore("c-1", "Ada"), Today)))
            .Then(new ChoreClaimed("c-1", "Ada", Today));

        lines["view"] = Here(); Chores.Scenario("A view")
            .Given(Dishes)
            .ThenView("Chore Board", h => ChoreBoard.Project(h, Today), new { chores = new[] { new { name = "Dishes" } } });

        lines["override"] = Here(); Chores.Scenario("An explicit slice")
            .Slice(typeof(CreateChoreSlice))   // a static class can't be a type argument
            .Given(Dishes)
            .When("Claim Chore", new ClaimChore("c-1", "Nova"), (h, c) => ClaimChoreSlice.Decide(h, c, Today))
            .Then(new ChoreClaimed("c-1", "Nova", Today));

        lines["override-generic"] = Here(); Chores.Scenario("An explicit slice by type argument")
            .Slice<ChoreBoard>("Project")
            .Given(Dishes)
            .When("Claim Chore", new ClaimChore("c-1", "Nova"), (h, c) => ClaimChoreSlice.Decide(h, c, Today))
            .Then(new ChoreClaimed("c-1", "Nova", Today));

        lines["override-missing"] = Here(); Chores.Scenario("An explicit slice with no such method")
            .Slice(typeof(ChoreState), "Nope")
            .Given(Dishes)
            .When("Claim Chore", h => Decision.Nothing)
            .ThenNothing();

        lines["nothing"] = Here(); Chores.Scenario("Nothing interesting called")
            .Given(Dishes)
            .When("Claim Chore", h => Decision.Nothing)
            .ThenNothing();

        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(TestExport.Directory, "SourceTests.test.json")))!.AsArray();
        JsonObject Entry(string title) => json.Single(s => (string)s!["title"]! == title)!.AsObject();

        // spec: repo-relative, forward slashes, the Scenario(...) line; after then, before slice.
        var lambda = Entry("A lambda calling Decide with extra args");
        string.Join(",", lambda.Select(kv => kv.Key)).ShouldBe("chapter,title,given,when,whenData,then,spec,slice");
        ((string)lambda["spec"]!["file"]!).ShouldBe(Specs);
        ((int)lambda["spec"]!["line"]!).ShouldBe(lines["lambda"]);

        ShouldBeSlice(lambda, typeof(ClaimChoreSlice), "Decide", DecideLine("ClaimChore cmd, DateOnly today"));
        ShouldBeSlice(Entry("A method group"), typeof(CreateChoreSlice), "Decide", DecideLine("CreateChore cmd)"));
        ShouldBeSlice(Entry("A helper in the spec"), typeof(ClaimChoreSlice), "Decide", DecideLine("ClaimChore cmd, DateOnly today"));
        ShouldBeSlice(Entry("A nested lambda"), typeof(ClaimChoreSlice), "Decide", DecideLine("ClaimChore cmd, DateOnly today"));
        ShouldBeSlice(Entry("A view"), typeof(ChoreBoard), "Project", LineAfter("public static ChoreBoard Project("));
        ShouldBeSlice(Entry("An explicit slice"), typeof(CreateChoreSlice), "Decide", DecideLine("CreateChore cmd)"));

        ShouldBeSlice(Entry("An explicit slice by type argument"), typeof(ChoreBoard), "Project", LineAfter("public static ChoreBoard Project("));

        var missing = Entry("An explicit slice with no such method")["slice"]!.AsObject();
        string.Join(",", missing.Select(kv => kv.Key)).ShouldBe("type,method");
        ((string)missing["type"]!).ShouldBe(typeof(ChoreState).FullName);
        ((string)missing["method"]!).ShouldBe("Nope");

        var nothing = Entry("Nothing interesting called");
        nothing.ContainsKey("slice").ShouldBeFalse();
        ((int)nothing["spec"]!["line"]!).ShouldBe(lines["nothing"]);

        foreach (var (key, line) in lines)
            json.Count(s => (int)s!["spec"]!["line"]! == line).ShouldBe(1, key);
    }

    [Theory]
    [InlineData("/_/tests/App.Tests/Specs.cs", "tests/App.Tests/Specs.cs")]
    [InlineData("/nowhere-near-a-repo/Specs.cs", "/nowhere-near-a-repo/Specs.cs")]
    public void Paths_are_made_repo_relative(string path, string expected) =>
        GwtSource.RepoRelative(path).ShouldBe(expected);

    [Fact]
    public void A_path_in_a_repo_is_relative_to_the_folder_holding_dot_git()
    {
        var root = Path.Combine(Path.GetTempPath(), "gwt-root-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "tests", "A"));
        File.WriteAllText(Path.Combine(root, ".git"), "gitdir: elsewhere");   // a worktree's .git file
        try
        {
            GwtSource.RepoRelative(Path.Combine(root, "tests", "A", "Specs.cs")).ShouldBe("tests/A/Specs.cs");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static T Run<T>(Func<T> f) => f();

    private static int Here([CallerLineNumber] int line = 0) => line;

    private static void ShouldBeSlice(JsonObject entry, Type type, string method, int line)
    {
        var slice = entry["slice"]!.AsObject();
        ((string)slice["type"]!).ShouldBe(type.FullName);
        ((string)slice["method"]!).ShouldBe(method);
        ((string)slice["file"]!).ShouldBe(FixturesFile);
        // Debug's first sequence point is the method's `{`; Release drops it for the first statement.
        ((int)slice["line"]!).ShouldBeOneOf(line, line + 1);
    }

    // The line after the signature: its `{`, or an expression body's line.
    private static int DecideLine(string signatureTail) =>
        LineAfter($"public static Decision Decide(IReadOnlyList<object> history, {signatureTail}");

    private static int LineAfter(string text)
    {
        var lines = File.ReadAllLines(FindUp(FixturesFile));
        return Array.FindIndex(lines, l => l.Contains(text)) + 2;
    }

    // From the test's bin folder up to the repo (CallerFilePath may be a deterministic /_/ path).
    private static string FindUp(string relative)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, relative))) return Path.Combine(d.FullName, relative);
        throw new FileNotFoundException(relative);
    }
}
