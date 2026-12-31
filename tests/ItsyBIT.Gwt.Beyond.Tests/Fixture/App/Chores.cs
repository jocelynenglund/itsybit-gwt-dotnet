using ItsyBIT.Decisions;

namespace Fixture.App;

public sealed record ChoreAdded(string Name, int Stars, string? Note);
public sealed record ChoreDone(string Name, string By);
public sealed record ChoreRemoved(string Name);
public sealed record StarsAwarded(string Kid, int Stars);
public sealed record AddChore(string Name, int Stars, string? Note = null);

public static class AddChoreSlice
{
    public static Decision Decide(IReadOnlyList<object> history, AddChore command)
    {
        if (string.IsNullOrWhiteSpace(command.Name)) return Decision.Invalid("a chore needs a name");
        if (history.OfType<ChoreAdded>().Any(c => c.Name == command.Name)) return Decision.Conflict("already there");
        var stars = command.Stars > 5 ? 5 : command.Stars;
        var note = command.Note ?? "";
        return Decision.Accept(new ChoreAdded(command.Name, stars, note.Length > 0 && note != "-" ? note : null));
    }
}

public static class DoneSlice
{
    public static Decision Decide(IReadOnlyList<object> history, string name, string by)
    {
        var chore = history.OfType<ChoreAdded>().LastOrDefault(c => c.Name == name);
        if (chore is null)
        {
            return Decision.NotFound("no such chore");
        }
        var bonus = chore.Stars switch { 1 => 1, 5 => 10, _ => chore.Stars };
        return Decision.Accept(new ChoreDone(name, by), new StarsAwarded(by, bonus));
    }
}

public static class RemoveSlice
{
    public static Decision Decide(IReadOnlyList<object> history, string name) =>
        history.OfType<ChoreAdded>().Any(c => c.Name == name)
            ? Decision.Accept(new ChoreRemoved(name))
            : Decision.Nothing;
}

public static class StubSlice
{
    public static Decision Decide(IReadOnlyList<object> history, string name) => throw new NotBuiltYetException();
}
