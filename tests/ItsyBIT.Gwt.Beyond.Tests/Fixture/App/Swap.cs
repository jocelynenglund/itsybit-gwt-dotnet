using ItsyBIT.Decisions;

namespace Fixture.App;

public sealed record ChoresSwapped(string From, string To);

// Slices no scenario names at all, planned or not.
public static class SwapSlice
{
    public static Decision Decide(IReadOnlyList<object> history, string from, string to)
    {
        if (from == to) return Decision.Invalid("you can't swap with yourself");
        return history.OfType<ChoreDone>().Any(d => d.By == from)
            ? Decision.Accept(new ChoresSwapped(from, to))
            : Decision.Conflict("nothing to swap");
    }
}

public static class SwapList
{
    public static int Project(IReadOnlyList<object> history) => history.OfType<ChoresSwapped>().Count();
}

public static class NotASlice
{
    public static double Project(double length) => length > 1 ? 1 : length;
}
