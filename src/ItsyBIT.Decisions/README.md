# ItsyBIT.Decisions

`Decision` is what a pure event-sourced slice returns. It is either the events to append (none
means "accepted, nothing changed") or a refusal with an error and an `ErrorKind`. It has no
dependencies and works with any store.

```csharp
public static Decision Decide(IReadOnlyList<object> history, ClaimChore cmd, DateOnly today)
{
    var chore = ChoreState.From(history, cmd.ChoreId);         // the slice folds its own state
    if (chore.Name is null) return Decision.NotFound("No such chore");
    if (chore.ClaimedBy == cmd.By) return Decision.Nothing;
    if (chore.ClaimedBy is not null) return Decision.Conflict("Taken");
    return Decision.Accept(new ChoreClaimed(cmd.ChoreId, cmd.By, today));
}
```

The endpoint loads the history, calls `Decide`, then appends `Events` or answers
`Kind.StatusCode()` (400 / 403 / 404 / 409) with `Error`. Specs call `Decide` directly with
`ItsyBIT.Gwt`. Its README describes the whole convention.
