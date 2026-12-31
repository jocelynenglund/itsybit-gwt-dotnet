using System.Text.RegularExpressions;

namespace ItsyBIT.Gwt.Beyond;

/// <summary>A scenario the tests have, by the names it runs under.</summary>
public sealed record Tested(string? Chapter, string Title);

public sealed record TitleOnly(string? Chapter, string Title, string? TestChapter);

public sealed record Matches(int Matched, IReadOnlyList<TitleOnly> TitleOnly, IReadOnlyList<Planned> WithoutTest,
    IReadOnlyList<Tested> Selected, IReadOnlyList<Tested> NotInPlan);

/// <summary>Chapter + title; failing that, a title that one (chapter, title) on each side has.</summary>
public static partial class Matching
{
    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    // Event Book adds these to a scenario's name when it reads a test export; they aren't part of the title
    [GeneratedRegex(@" · (records nothing|then also .+)$")]
    private static partial Regex Added();

    public static string Norm(string? s) => Added().Replace(Spaces().Replace((s ?? "").Trim(), " ").ToLowerInvariant(), "");

    public static (string, string) Key(string? chapter, string title) => (Norm(chapter), Norm(title));

    public static Matches Match(IReadOnlyList<Planned> plan, IReadOnlyList<Tested> tests)
    {
        var byPair = tests.ToLookup(t => Key(t.Chapter, t.Title));
        var testTitles = tests.Select(t => Key(t.Chapter, t.Title)).Distinct().ToLookup(k => k.Item2);
        var planTitles = plan.Select(p => Key(p.Chapter, p.Title)).Distinct().ToLookup(k => k.Item2);

        var selected = new HashSet<Tested>();
        var titleOnly = new List<TitleOnly>();
        var without = new List<Planned>();
        var matched = 0;
        foreach (var p in plan)
        {
            var key = Key(p.Chapter, p.Title);
            var found = byPair[key].ToList();
            if (found.Count == 0 && planTitles[key.Item2].Count() == 1 && testTitles[key.Item2].Count() == 1)
            {
                found = byPair[testTitles[key.Item2].Single()].ToList();
                titleOnly.Add(new TitleOnly(p.Chapter, p.Title, found[0].Chapter));
            }
            if (found.Count == 0) { without.Add(p); continue; }
            matched++;
            selected.UnionWith(found);
        }
        return new Matches(matched, titleOnly, without,
            tests.Where(selected.Contains).ToList(), tests.Where(t => !selected.Contains(t)).ToList());
    }
}
