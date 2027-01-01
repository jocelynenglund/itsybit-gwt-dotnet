using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ItsyBIT.Gwt.Beyond;

public sealed record Result(Report Report, int NoSlice, IReadOnlyList<string> Notes);

/// <summary>
/// Two runs in a copy of the repo. The first notes which scenarios there are (with the spec hooks
/// only) and gives their slices through GWT_EXPORT. The second puts probes in those slice files and
/// runs the planned scenarios' tests; only what ran during a planned scenario counts.
/// </summary>
public static partial class Beyond
{
    private sealed record Slice(string Type, string Method, string File, int Line);
    private sealed record Export(string? Chapter, string Title, bool Pending, Slice? Slice);
    private sealed record TestRun(
        List<(string? Chapter, string Title, string Test)> Created,
        List<((string? Chapter, string Title) Scenario, int Probe)> Hits,
        List<Export> Exported,
        HashSet<string> FailedTests,
        string Output);

    [GeneratedRegex(@"^\s*(?:\d+>)?(?<file>[^\r\n(]+?)\((?<line>\d+),\d+\): error ", RegexOptions.Multiline)]
    private static partial Regex CompileError();

    public static Result Run(Options options)
    {
        var plan = Plan.Read(options.Plans);
        using var work = new Workspace(options.Project);
        var hooks = new Hooks(work.Repo);

        foreach (var file in Directory.EnumerateFiles(work.Repo, "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var source = File.ReadAllText(file);
            if (!source.Contains("Scenario")) continue;
            var name = hooks.For(file);
            var edits = SpecHooks.Find(source, name);
            if (edits.Count == 0) continue;
            hooks.Spec[file] = edits;
            File.WriteAllText(file, Edits.Apply(source, edits));
            hooks.Add(file);
        }

        var build = Build(work);
        if (build.Exit != 0) throw new Refusal($"the tests can't be built:\n{Tail(work.Clean(build.Output))}");

        // ── first run: which scenarios, and where their slices are ──
        var listed = RunTests(work, "list", null);
        if (listed.Created.Count == 0 && listed.Exported.Count == 0)
            throw new Refusal($"the tests ran no scenarios. They need ItsyBIT.Gwt.\n{Tail(work.Clean(listed.Output))}");

        var tests = listed.Created.Select(c => new Tested(c.Chapter, c.Title))
            .Concat(listed.Exported.Select(e => new Tested(e.Chapter, e.Title)))
            .Distinct()
            .OrderBy(t => t.Chapter ?? "", StringComparer.Ordinal).ThenBy(t => t.Title, StringComparer.Ordinal)
            .ToList();
        var matches = Matching.Match(plan, tests);
        if (matches.Matched == 0) throw new Refusal($"none of the plan's {plan.Count} scenarios has a test.");
        var selected = matches.Selected.Select(t => (t.Chapter, t.Title)).ToHashSet();

        // ── second run: probes in the slice files, the planned tests only ──
        var named = listed.Exported.Where(e => e.Slice is not null).Select(e => e.Slice!).Distinct().ToList();
        // the ones no scenario names, planned or not
        var others = SliceFinder.Find(work.Repo, work.Project)
            .Where(f => !named.Any(s => s.File == f.File && s.Type == f.Type && s.Method == f.Method))
            .Select(f => new Slice(f.Type, f.Method, f.File, f.Line));
        var slices = named.Concat(others)
            .OrderBy(s => s.File, StringComparer.Ordinal).ThenBy(s => s.Type, StringComparer.Ordinal).ThenBy(s => s.Method, StringComparer.Ordinal)
            .ToList();
        var planned = listed.Exported.Where(e => e.Slice is not null && selected.Contains((e.Chapter, e.Title)))
            .Select(e => e.Slice!.File).ToHashSet();

        var probes = new SortedDictionary<string, SliceProbes>(StringComparer.Ordinal);
        var nextId = 0;
        foreach (var relative in slices.Select(s => s.File).Distinct())
        {
            var file = Path.Combine(work.Repo, relative);
            if (!File.Exists(file)) continue;
            var found = new SliceProbes(File.ReadAllText(file), ref nextId);
            probes[relative] = found;
            hooks.Add(file);
        }
        var notes = BuildWithProbes(work, hooks, probes);

        var filter = listed.Created.Where(c => selected.Contains((c.Chapter, c.Title))).Select(c => c.Test).Distinct().Order(StringComparer.Ordinal).ToList();
        var whole = string.Join("|", filter.Select(t => $"FullyQualifiedName={t}"));
        var narrowed = filter.Count > 0 && filter.All(t => t.Length > 0) && whole.Length < 30_000;
        var ran = RunTests(work, "run", narrowed ? whole : null);
        var differs = Differences(listed, ran, selected);
        if (narrowed && differs.Count > 0) differs = Differences(listed, ran = RunTests(work, "again", null), selected);
        if (differs.Count > 0)
            throw new Refusal("the planned scenarios ended differently on the second run (a flaky test, or the probes changed what the code does):\n  "
                              + string.Join("\n  ", differs));

        // ── the list ──
        var hit = ran.Hits.Where(h => selected.Contains(h.Scenario)).Select(h => h.Probe).ToHashSet();
        var beyond = new List<Unreached>();
        var wired = 0;
        foreach (var (file, found) in probes)
        {
            var skip = new List<Microsoft.CodeAnalysis.SyntaxNode>();
            var unreached = new List<Microsoft.CodeAnalysis.SyntaxNode>();
            foreach (var slice in slices.Where(s => s.File == file))
            {
                var methods = found.Methods(slice.Type, slice.Method);
                var inside = found.Probes.Where(p => methods.Any(m => m.Span.Contains(p.Node.Span))).ToList();
                var reached = inside.Count == 0
                    ? listed.Exported.Any(e => e.Slice == slice && selected.Contains((e.Chapter, e.Title)))
                    : inside.Any(p => hit.Contains(p.Id));
                if (reached) continue;
                var line = methods.Count > 0 ? found.LineOf(methods[0].Identifier.SpanStart) : slice.Line;
                beyond.Add(new Unreached(file, line, $"the whole slice ({slice.Type.Split('.', '+')[^1]}.{slice.Method})", "slice"));
                unreached.AddRange(methods);
            }
            var wiring = found.Wiring(slices.Where(s => s.File == file).SelectMany(s => found.Methods(s.Type, s.Method)).ToList<Microsoft.CodeAnalysis.SyntaxNode>());
            wired += wiring.Count;
            skip.AddRange(wiring);
            // a slice that never ran is one line, and its refusals: the plan didn't ask for those either.
            // In a file no planned scenario names, only the refusals count
            beyond.AddRange(found.NotReached(file, hit, [.. skip, .. unreached]).Where(u => planned.Contains(file) || u.Kind == "refusal"));
            if (unreached.Count > 0)
                beyond.AddRange(found.NotReached(file, hit, skip, unreached).Where(u => u.Kind == "refusal"));
        }
        if (wired > 0) notes.Add($"not looked at: {wired} web endpoint method(s) in the slice files (no scenario can run them)");

        var failed = Outcomes(listed, ran, matches.Selected);
        var noSlice = matches.Selected.Count(t => listed.Exported.Any(e => e.Chapter == t.Chapter && e.Title == t.Title)
                                                  && !listed.Exported.Any(e => e.Chapter == t.Chapter && e.Title == t.Title && e.Slice is not null));
        var report = new Report(
            new PlanSummary(plan.Count, matches.Matched, matches.TitleOnly, matches.WithoutTest),
            matches.NotInPlan, failed,
            beyond.Distinct().OrderBy(u => u.File, StringComparer.Ordinal).ThenBy(u => u.Line).ThenBy(u => u.Code, StringComparer.Ordinal).ToList());
        return new Result(report, noSlice, notes);
    }

    // ── building ─────────────────────────────────────────────────────────────

    private static (int Exit, string Output) Build(Workspace work) => work.Dotnet(
    [
        "build", work.Project, "--nologo",
        "-p:TreatWarningsAsErrors=false", "-p:RunAnalyzers=false", "-p:UseSharedCompilation=false",
        "-p:EnableSourceControlManagerQueries=false",
    ]);

    // Writes the probes in and builds; where the compiler refuses one, it is changed or left out.
    private static List<string> BuildWithProbes(Workspace work, Hooks hooks, SortedDictionary<string, SliceProbes> probes)
    {
        for (var attempt = 0; ; attempt++)
        {
            foreach (var (relative, found) in probes)
            {
                var file = Path.Combine(work.Repo, relative);
                File.WriteAllText(file, found.Instrument(hooks.For(file), hooks.Spec.GetValueOrDefault(file) ?? []));
            }
            var build = Build(work);
            if (build.Exit == 0) break;

            var changed = false;
            var errors = CompileError().Matches(build.Output)
                .Select(m => (File: Path.GetRelativePath(work.Repo, m.Groups["file"].Value.Trim()).Replace('\\', '/'), Line: int.Parse(m.Groups["line"].Value)))
                .Distinct().ToList();
            foreach (var (file, line) in errors)
                if (probes.TryGetValue(file, out var found))
                    changed |= attempt < 4 ? found.Retreat(line) : found.GiveUpExpressions();
            if (!changed || attempt > 6) throw new Refusal($"the slice files don't build with probes in them:\n{Tail(work.Clean(build.Output))}");
        }

        return probes
            .SelectMany(p => p.Value.Probes.Where(x => !x.IsStatement && x.Mode == ProbeMode.None).Select(x => $"not looked at (no probe fits): {p.Key}:{x.Line}  {SliceProbes.Tidy(x.Code)}"))
            .ToList();
    }

    // ── running ──────────────────────────────────────────────────────────────

    private static TestRun RunTests(Workspace work, string name, string? filter)
    {
        var dir = Path.Combine(work.Temp, name);
        var export = Path.Combine(dir, "export");
        var results = Path.Combine(dir, "results");
        var hits = Path.Combine(dir, "hits.jsonl");
        Directory.CreateDirectory(export);

        List<string> args = ["test", work.Project, "--no-build", "--nologo", "--logger", "trx", "--results-directory", results];
        if (filter is not null) args.AddRange(["--filter", filter]);
        // one test at a time: "the scenario that is running" has to be one
        args.AddRange(["--", "xUnit.ParallelizeTestCollections=false", "NUnit.NumberOfTestWorkers=0"]);
        var (_, output) = work.Dotnet(args, new Dictionary<string, string> { ["GWT_EXPORT"] = export, ["GWT_BEYOND_HITS"] = hits });

        var records = File.Exists(hits)
            ? File.ReadAllLines(hits).Select(l => JsonSerializer.Deserialize<string?[]>(l)!).ToList()
            : [];
        return new TestRun(
            records.Where(r => r[0] == "s").Select(r => (r[1], r[2]!, r[3] ?? "")).ToList(),
            records.Where(r => r[0] == "h").Select(r => ((r[1], r[2]!), int.Parse(r[3]!))).ToList(),
            ReadExport(export),
            FailedTests(results),
            output);
    }

    private static List<Export> ReadExport(string dir)
    {
        var found = new List<Export>();
        foreach (var file in Directory.EnumerateFiles(dir, "*.test.json").Order(StringComparer.Ordinal))
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { MaxDepth = 256 });
            foreach (var e in document.RootElement.EnumerateArray())
            {
                Slice? slice = null;
                if (e.TryGetProperty("slice", out var s) && s.TryGetProperty("file", out var f))
                    slice = new Slice(s.GetProperty("type").GetString()!, s.GetProperty("method").GetString()!, f.GetString()!,
                        s.TryGetProperty("line", out var l) ? l.GetInt32() : 1);
                found.Add(new Export(e.GetProperty("chapter").GetString(), e.GetProperty("title").GetString()!,
                    e.TryGetProperty("pending", out var p) && p.GetBoolean(), slice));
            }
        }
        return found;
    }

    private static HashSet<string> FailedTests(string results)
    {
        var failed = new HashSet<string>(StringComparer.Ordinal);
        if (!Directory.Exists(results)) return failed;
        foreach (var file in Directory.EnumerateFiles(results, "*.trx"))
        {
            var xml = XDocument.Load(file);
            var ns = xml.Root!.Name.Namespace;
            var broken = xml.Descendants(ns + "UnitTestResult").Where(r => (string?)r.Attribute("outcome") == "Failed")
                .Select(r => (string?)r.Attribute("testId")).ToHashSet();
            foreach (var test in xml.Descendants(ns + "UnitTest").Where(t => broken.Contains((string?)t.Attribute("id"))))
                if (test.Element(ns + "TestMethod") is { } method)
                    failed.Add($"{(string?)method.Attribute("className")}.{((string?)method.Attribute("name"))?.Split('(')[0]}");
        }
        return failed;
    }

    // A scenario that concluded is in the export; a planned one that isn't, failed. When all of a
    // failed test's scenarios are there, it was the last one (an assert after its Then).
    private static HashSet<(string?, string)> Broken(TestRun run, (string? Chapter, string Title)[] scenarios)
    {
        var exported = run.Exported.Select(e => (e.Chapter, e.Title)).ToHashSet();
        var broken = scenarios.Where(s => !exported.Contains(s)).ToHashSet();
        foreach (var test in run.FailedTests)
        {
            var mine = run.Created.Where(c => c.Test == test).Select(c => (c.Chapter, c.Title)).ToList();
            if (mine.Count > 0 && mine.All(exported.Contains)) broken.Add(mine[^1]);
        }
        return broken.Where(scenarios.Contains).Select(s => (s.Chapter, s.Title)).ToHashSet();
    }

    private static List<string> Differences(TestRun first, TestRun second, HashSet<(string? Chapter, string Title)> selected)
    {
        static HashSet<(string?, string, bool)> Ends(TestRun run, HashSet<(string?, string)> of) =>
            run.Exported.Where(e => of.Contains((e.Chapter, e.Title))).Select(e => (e.Chapter, e.Title, e.Pending)).ToHashSet();
        var of = selected.Select(s => (s.Chapter, s.Title)).ToHashSet();
        var before = Ends(first, of);
        before.SymmetricExceptWith(Ends(second, of));
        return before.Select(e => $"{e.Item1} › {e.Item2}").Distinct().Order(StringComparer.Ordinal).ToList();
    }

    private static List<Failed> Outcomes(TestRun listed, TestRun ran, IReadOnlyList<Tested> selected)
    {
        var scenarios = selected.Select(t => (t.Chapter, t.Title)).ToArray();
        var broken = Broken(listed, scenarios);
        broken.UnionWith(Broken(ran, scenarios));
        return selected.Select(t =>
                broken.Contains((t.Chapter, t.Title)) ? new Failed(t.Chapter, t.Title, "failed")
                : listed.Exported.Any(e => e.Pending && e.Chapter == t.Chapter && e.Title == t.Title) ? new Failed(t.Chapter, t.Title, "pending")
                : null)
            .OfType<Failed>().ToList();
    }

    private static string Tail(string text) => string.Join("\n", text.TrimEnd().Split('\n').TakeLast(40));

    /// <summary>Which project each rewritten file belongs to, and the helper added to it.</summary>
    private sealed class Hooks(string repo)
    {
        private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);
        public Dictionary<string, List<Edit>> Spec { get; } = new(StringComparer.Ordinal);

        private string ProjectDir(string file)
        {
            for (var d = new FileInfo(file).Directory; d is not null && d.FullName.Length >= repo.Length; d = d.Parent)
                if (d.EnumerateFiles("*.csproj").Any()) return d.FullName;
            return repo;
        }

        public string For(string file)
        {
            var dir = ProjectDir(file);
            if (!_names.TryGetValue(dir, out var name)) _names[dir] = name = $"GwtBeyond{_names.Count}";
            return name;
        }

        public void Add(string file) => File.WriteAllText(Path.Combine(ProjectDir(file), "__GwtBeyond.g.cs"), SpecHooks.Helper(For(file)));
    }
}
