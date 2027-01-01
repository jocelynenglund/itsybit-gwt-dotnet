using ItsyBIT.Decisions;

namespace Chores;

public record ChoreCreated(string ChoreId, string Name);
public record ChoreClaimed(string ChoreId, string By);
public record ClaimChore(string ChoreId, string By);

public static class ClaimChoreSlice
{
    public static Decision Decide(IReadOnlyList<object> history, ClaimChore command)
    {
        if (!history.OfType<ChoreCreated>().Any(e => e.ChoreId == command.ChoreId))
            return Decision.NotFound("No such chore");
        if (history.OfType<ChoreClaimed>().Any(e => e.ChoreId == command.ChoreId))
            return Decision.Conflict("Someone else has taken that one");
        return Decision.Accept(new ChoreClaimed(command.ChoreId, command.By));
    }
}
