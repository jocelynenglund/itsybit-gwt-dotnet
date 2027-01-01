using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ItsyBIT.Gwt.Beyond;

public sealed record Unreached(string File, int Line, string Code, string Kind);
public sealed record Failed(string? Chapter, string Title, string Status);
public sealed record PlanSummary(int Scenarios, int Matched, IReadOnlyList<TitleOnly> TitleOnly, IReadOnlyList<Planned> WithoutTest);

/// <summary>The same shape, and the same headings, as the JavaScript gwt-beyond.</summary>
public sealed record Report(PlanSummary Plan, IReadOnlyList<Tested> TestsNotInPlan, IReadOnlyList<Failed> Failed, IReadOnlyList<Unreached> Beyond)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json) + "\n";

    private static bool Blocks(Unreached u, string? failOn) =>
        (failOn is not null && u.Kind == "refusal") || (failOn == "all" && u.Kind is "slice" or "branch");

    public static string Red(string line, bool colour) => colour ? $"\u001b[31m{line}\u001b[39m" : line;

    /// <summary>Why --fail-on stops the build, or null when it doesn't. Small fallbacks never do.</summary>
    public string? Blocked(string? failOn)
    {
        if (failOn is null) return null;
        var n = Beyond.Count(u => Blocks(u, failOn));
        var what = failOn == "refusals" ? (n == 1 ? "refusal" : "refusals") : n == 1 ? "piece of code" : "pieces of code";
        return n > 0 ? $"--fail-on {failOn}: {n} {what} no planned scenario reaches" : null;
    }

    /// <summary>With failOn, what stops the build is marked as a failure: ✖, and red in a terminal.</summary>
    public string ToText(bool all, int noSlice, string? failOn = null, bool colour = false)
    {
        var text = new StringBuilder();
        void Line(string s = "") => text.Append(s).Append('\n');
        void Section(string head, IEnumerable<string> lines)
        {
            var list = lines.ToList();
            if (list.Count == 0) return;
            Line();
            Line($"{head} ({list.Count})");
            foreach (var l in list) Line(l);
        }
        static string Name(string? chapter, string title) => $"  {chapter ?? "(no chapter)"} › {title}";
        string At(Unreached u) => Blocks(u, failOn)
            ? Red($"  ✖ {u.File}:{u.Line}  {u.Code}", colour)
            : $"  {u.File}:{u.Line}  {u.Code}";

        Line($"{Plan.Scenarios} scenarios in the plan, {Plan.Matched} with a test, {Plan.WithoutTest.Count} without.");
        Section("Planned, and failing", Failed.Where(f => f.Status == "failed").Select(f => Name(f.Chapter, f.Title)));
        Section("Planned, and pending (not built yet)", Failed.Where(f => f.Status == "pending").Select(f => Name(f.Chapter, f.Title)));
        Section("Planned, without a test", Plan.WithoutTest.Select(p => Name(p.Chapter, p.Title)));
        Section("Matched by title only (chapter names differ)",
            Plan.TitleOnly.Select(t => $"  {t.Title}: plan \"{t.Chapter}\", tests \"{t.TestChapter}\""));
        Section("Tests that are not in the plan", TestsNotInPlan.Select(t => Name(t.Chapter, t.Title)));

        Line();
        Line(Beyond.Count > 0 ? "Code no planned scenario reaches:" : "The planned scenarios reach all the code in the slice files.");
        Section("Refusals", Beyond.Where(u => u.Kind == "refusal").Select(At));
        Section("Other branches", Beyond.Where(u => u.Kind is "slice" or "branch").Select(At));
        var small = Beyond.Where(u => u.Kind == "small").ToList();
        if (all) Section("Small fallbacks", small.Select(At));
        else if (small.Count > 0)
        {
            Line();
            Line($"+ {small.Count} small fallback{(small.Count == 1 ? "" : "s")} (?? null, : 0): --all shows them");
        }
        if (noSlice > 0)
        {
            Line();
            Line($"{noSlice} planned test(s) name no slice, so their code isn't looked at: .Slice<T>() names it.");
        }
        return text.ToString();
    }
}
