namespace ItsyBIT.Gwt.Tests;

// A tiny chore domain written THE way: plain records for events, commands and state; each
// command slice a pure Decide(history, command, …) that folds its own state and returns a
// Decision; each view a pure Project(history, …). No store type anywhere.

public enum Cadence { Daily, Weekly }

// ── events ──────────────────────────────────────────────────────────────────
public sealed record ChoreCreated(string ChoreId, string Name, Cadence Cadence);
public sealed record ChoreClaimed(string ChoreId, string By, DateOnly On);
public sealed record ChoreReleased(string ChoreId, string By, DateOnly On);

// ── commands ────────────────────────────────────────────────────────────────
public sealed record CreateChore(string ChoreId, string Name, Cadence Cadence);
public sealed record ClaimChore(string ChoreId, string By);

/// <summary>One chore's state, folded from its history by the slice itself.</summary>
public sealed record ChoreState(string? Name, string? ClaimedBy, DateOnly? ClaimedOn)
{
    public bool Exists => Name is not null;

    public static ChoreState From(IReadOnlyList<object> history, string choreId) =>
        history.Aggregate(new ChoreState(null, null, null), (s, e) => e switch
        {
            ChoreCreated c when c.ChoreId == choreId => s with { Name = c.Name },
            ChoreClaimed c when c.ChoreId == choreId => s with { ClaimedBy = c.By, ClaimedOn = c.On },
            ChoreReleased r when r.ChoreId == choreId => s with { ClaimedBy = null, ClaimedOn = null },
            _ => s,
        });
}

public static class Errors
{
    public const string NameRequired = "Name is required";
    public const string AlreadyExists = "That chore already exists";
    public const string NoSuchChore = "No such chore";
    public const string Taken = "Someone else has taken that one today";
}

public static class CreateChoreSlice
{
    public static Decision Decide(IReadOnlyList<object> history, CreateChore cmd)
    {
        if (string.IsNullOrWhiteSpace(cmd.Name)) return Decision.Invalid(Errors.NameRequired);
        if (ChoreState.From(history, cmd.ChoreId).Exists) return Decision.Conflict(Errors.AlreadyExists);
        return Decision.Accept(new ChoreCreated(cmd.ChoreId, cmd.Name.Trim(), cmd.Cadence));
    }
}

public static class ClaimChoreSlice
{
    /// <summary>A claim lasts for its day. Claiming what you already hold changes nothing.</summary>
    public static Decision Decide(IReadOnlyList<object> history, ClaimChore cmd, DateOnly today)
    {
        var chore = ChoreState.From(history, cmd.ChoreId);
        if (!chore.Exists) return Decision.NotFound(Errors.NoSuchChore);
        var holder = chore.ClaimedOn == today ? chore.ClaimedBy : null;
        if (holder == cmd.By) return Decision.Nothing;
        if (holder is not null) return Decision.Conflict(Errors.Taken);
        return Decision.Accept(new ChoreClaimed(cmd.ChoreId, cmd.By, today));
    }
}

/// <summary>A view: what the chore board shows, projected from the history.</summary>
public sealed record ChoreBoard(IReadOnlyList<ChoreBoard.Row> Chores)
{
    public sealed record Row(string ChoreId, string Name, Cadence Cadence, string? TakenBy);

    public static ChoreBoard Project(IReadOnlyList<object> history, DateOnly today) =>
        new(history.OfType<ChoreCreated>()
            .Select(c => new Row(c.ChoreId, c.Name, c.Cadence,
                ChoreState.From(history, c.ChoreId) is { ClaimedOn: var on, ClaimedBy: var by } && on == today ? by : null))
            .ToList());
}
