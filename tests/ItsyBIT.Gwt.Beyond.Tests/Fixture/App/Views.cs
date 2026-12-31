using System.Linq.Expressions;

namespace Fixture.App;

public sealed record Row(string Name, int Stars, string Label);

public static class ChoreList
{
    public static IReadOnlyList<Row> Project(IReadOnlyList<object> history)
    {
        var rows = new List<Row>();
        history.OfType<ChoreAdded>().ToList().ForEach(c => rows.Add(new Row(c.Name, c.Stars, Label(c))));
        Expression<Func<Row, bool>> big = r => r.Stars > 3 || r.Name == "";
        foreach (var removed in history.OfType<ChoreRemoved>())
            rows.RemoveAll(r => r.Name == removed.Name);
        return rows.OrderByDescending(big.Compile()).ThenBy(r => r.Name).Select(r => r with { Stars = Math.Max(r.Stars, 0) }).ToList();
    }

    private static string Label(ChoreAdded c)
    {
        if (int.TryParse(c.Name, out var number) || c.Name.Length == 0)
            return "number " + number;
        object? extra = c.Note is null ? null : new();
        return extra is null ? c.Name : c.Note ?? throw new InvalidOperationException("no note");
    }
}

public static class KidStars
{
    public static int Project(IReadOnlyList<object> history)
    {
        var total = 0;
        foreach (var e in history)
        {
            if (e is not StarsAwarded s) continue;
            total += s.Stars;
        }
        return total;
    }
}

/// <summary>An automation: the morning after, a done chore comes back.</summary>
public static class Again
{
    public static ItsyBIT.Decisions.Decision Decide(IReadOnlyList<object> history, DateOnly today)
    {
        var done = history.OfType<ChoreDone>().LastOrDefault();
        if (done is null) return ItsyBIT.Decisions.Decision.Nothing;
        if (today.DayOfWeek == DayOfWeek.Sunday) return ItsyBIT.Decisions.Decision.Nothing;
        return ItsyBIT.Decisions.Decision.Accept(new ChoreAdded(done.Name, 1, null));
    }
}
