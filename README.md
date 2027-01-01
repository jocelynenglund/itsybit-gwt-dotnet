# ItsyBIT.Gwt

## How it works

You write down what should happen, as a small story:

- **Given** what has already happened: *the dishes were added, and Nova took them*
- **When** somebody does something: *Nils tries to take them*
- **Then** this is the answer: *"Someone else has taken that one"*

The library gives the "Given" to your code, runs the "When", and checks that the answer is the "Then". It needs no database or server, so it's quick.

The same stories can be saved as a picture of your app, so you can compare what you planned with what was built. And `gwt-beyond` shows you the rules in the code that no story asked for.

```
  Plan                 Test                  Code
  the stories   --->   each story,    --->   makes every
  you want             as a test             test pass
      ^                                          |
      |                                          v
      +--------------   Check   <----------------+
           gwt-beyond: is there a rule in
           the code that no story asked for?
           Add it to the plan, or take it out.
```

## The details

Given / When / Then scenarios for event-sourced slices. They run as ordinary unit tests (xunit,
NUnit, anything: a failure throws `GwtAssertionException`). With `GWT_EXPORT` set, they also
write down the event model they describe, using the events the code really produced, and
[Event Book](https://eventbook.itsybit.se) can import that as a model you can read and compare
with your plan. The JavaScript twin is [`itsybit-gwt`](https://github.com/jocelynenglund/itsybit-gwt).

It works with any store, because it never sees one. Slices are written to one convention
(below): plain classes in, a `Decision` out. The store stays in the endpoint.

| Package | Referenced by | What |
|---|---|---|
| `ItsyBIT.Decisions` | production code (the slices) | `Decision` and `ErrorKind`. No dependencies. |
| `ItsyBIT.Gwt` | the test project | `Gwt`, `GwtExport`, `HistoryChapter`. Depends only on `ItsyBIT.Decisions`. |
| `ItsyBIT.Gwt.Beyond` | nothing: a command-line tool | [`gwt-beyond`](src/ItsyBIT.Gwt.Beyond/README.md) lists the slice code your plan's scenarios never reach. |

`Decision` has its own package because the slices return it, and production code must not depend
on a test package.

## The convention: how a slice is written, whatever the store

- **Events, commands and state are plain classes or records.** Decision code never sees
  `IEvent`, `TaggedEvent`, or any store's types.
- **A command slice** exposes
  `public static Decision Decide(IReadOnlyList<object> history, TCommand command /*, now, … */)`.
  It folds the history into its own state itself, then returns a `Decision`.
- **A `Decision`** is either accepted with events (none means "records nothing", such as a
  double tap) or rejected with an error and an `ErrorKind`.
- **A view** exposes `public static TView Project(IReadOnlyList<object> history /*, keys */)`.
- **The store lives in the endpoint**: load the boundary's events, unwrap them to plain
  objects, call `Decide`, append the decision's events (with tags, for DCB) or answer the
  refusal.

```csharp
using ItsyBIT.Decisions;

public sealed record ClaimChore(string ChoreId, string By);
public sealed record ChoreClaimed(string ChoreId, string By, DateOnly On);

/// One chore's state, folded by the slice from plain events.
public sealed record ChoreState(string? Name, string? ClaimedBy, DateOnly? ClaimedOn)
{
    public static ChoreState From(IReadOnlyList<object> history, string choreId) =>
        history.Aggregate(new ChoreState(null, null, null), (s, e) => e switch
        {
            ChoreCreated c when c.ChoreId == choreId => s with { Name = c.Name },
            ChoreClaimed c when c.ChoreId == choreId => s with { ClaimedBy = c.By, ClaimedOn = c.On },
            ChoreReleased r when r.ChoreId == choreId => s with { ClaimedBy = null, ClaimedOn = null },
            _ => s,
        });
}

public static class ClaimChoreSlice
{
    public static Decision Decide(IReadOnlyList<object> history, ClaimChore cmd, DateOnly today)
    {
        var chore = ChoreState.From(history, cmd.ChoreId);
        if (chore.Name is null) return Decision.NotFound("No such chore");
        var holder = chore.ClaimedOn == today ? chore.ClaimedBy : null;
        if (holder == cmd.By) return Decision.Nothing;                         // a double tap
        if (holder is not null) return Decision.Conflict("Someone else has taken that one today");
        return Decision.Accept(new ChoreClaimed(cmd.ChoreId, cmd.By, today));
    }
}

public sealed record ChoreBoard(IReadOnlyList<ChoreBoard.Row> Chores)
{
    public sealed record Row(string ChoreId, string Name, string? TakenBy);
    public static ChoreBoard Project(IReadOnlyList<object> history, DateOnly today) => …;
}
```

`Decision`: `Accept(events…)`, `Nothing`, `Reject(error, kind)`, and `Invalid` / `Forbidden` /
`NotFound` / `Conflict(error)`. Read it back with `Accepted`, `Events`, `Error` and `Kind`.
`kind.StatusCode()` gives 400 / 403 / 404 / 409.

## Install

```bash
dotnet add src/MyApp package ItsyBIT.Decisions
dotnet add tests/MyApp.Tests package ItsyBIT.Gwt
dotnet tool install -g ItsyBIT.Gwt.Beyond      # optional: gwt-beyond
```

```xml
<!-- in the test project, so specs need no using lines -->
<Using Include="ItsyBIT.Gwt" />
<Using Include="ItsyBIT.Decisions" />
```

## Writing specs

One spec class per feature area (= the model's **chapter**), and one test per **scenario**:

```csharp
using static ItsyBIT.Gwt.Gwt;   // ANY, Event<T>(…), Where(…)

public class ChoresSpecs
{
    private static readonly HistoryChapter Chores = new("Chores");
    static readonly DateOnly Today = new(2026, 10, 24);
    static readonly ChoreCreated Dishes = new("c-1", "Dishes", Cadence.Daily);

    static Decision Claim(IReadOnlyList<object> history, ClaimChore cmd) => ClaimChoreSlice.Decide(history, cmd, Today);

    [Fact]
    public void Anybody_can_take_a_free_chore() =>
        Chores.Scenario("Anybody can take a free chore")
            .Given(Dishes)
            .When("Claim Chore", new ClaimChore("c-1", "Nova"), Claim)
            .Then(new ChoreClaimed("c-1", "Nova", Today));

    [Fact]
    public void A_taken_chore_cant_be_taken() =>
        Chores.Scenario("A chore somebody has taken can't be taken by anybody else that day")
            .Given(Dishes, new ChoreClaimed("c-1", "Nova", Today))
            .When("Claim Chore", new ClaimChore("c-1", "Nils"), Claim)
            .ThenNothing("Someone else has taken that one today", "Conflict");

    [Fact]
    public void The_board_shows_who_has_it() =>
        Chores.Scenario("The board shows who has taken a chore")
            .Given(Dishes, new ChoreClaimed("c-1", "Nova", Today))
            .ThenView("Chore Board", h => ChoreBoard.Project(h, Today), new { chores = new[] { new { takenBy = "Nova" } } });
}
```

- **`.Given(events…)`**: the history, in order, as plain event records. Lists are flattened,
  so `.Given(Base, extra)` works.
- **`.When("Command Name", input, (history, input) => Slice.Decide(history, input, …))`**: the
  name is the command's name in the model (the slice class split into words: `Claim Chore`).
  `input` is exported as `whenData` (camelCase), so the model's When shows the command's
  values. Pass the command record, or the form it's built from when the command also holds
  minted ids. `.When("Command Name", history => …)` also works, without `whenData`.
- **`.Then(events…)`**: exactly these events, in order. A typed record must match whole.
  `Event<T>(new { … })` or `Event("Type", new { … })` checks only the fields named (camelCase or
  PascalCase), and `Event<T>(new { })` checks only the type. `ANY` matches any value (generated
  ids, timestamps). `Where(json => …)` checks a field with a predicate.
- **`.ThenNothing()`**: no events, accepted with no change. It fails on a refusal.
  **`.ThenNothing(error, kind)`**: it must have been refused with exactly that error, and with
  that `ErrorKind` (by name, such as `"Conflict"`) if you give one.
- **`.ThenView("View Name", history => View.Project(history, …), expected)`**: no When. An
  anonymous object, nested objects and arrays included, checks only the fields named. Anything
  else, a view record or `null` included, must match whole.

Values are compared as JSON with `Gwt.Json`: web defaults (camelCase), and enums as their
names. An expected `Cadence.Weekly` and an expected `"Weekly"` both match a recorded
`Cadence.Weekly`.

A `[Theory]` works too. Give each row its own title if each row should show in the model. Rows
that share a title export once.

An app that still has its own decision type plugs in with one line, until it moves to
`ItsyBIT.Decisions`:

```csharp
public sealed class ShopChapter(string name) : HistoryChapter<MyShop.Decision>(name,
    d => d.Accepted ? Outcome.Recorded(d.Events) : Outcome.Refused(d.Error!, d.Kind.ToString()));
```

## The endpoint: where the store lives

The endpoint is infrastructure. It loads the boundary, unwraps it to plain events, decides,
and appends. No spec runs it; keep a few integration tests for it.

**Any store**, with whatever it offers to make read, decide and append one step (a stream lock, an
expected version). `IMyStore` stands for yours:

```csharp
app.MapPost("/chores/{choreId}/claim", async (string choreId, ClaimRequest req, IMyStore store, TimeProvider clock) =>
{
    var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
    var (stored, version) = await store.ReadAsync($"chore-{choreId}");
    var history = stored.Select(ChoreEvents.Decode).ToList();                  // stored event → plain record
    var d = ClaimChoreSlice.Decide(history, new ClaimChore(choreId, req.By), today);
    if (!d.Accepted) return Results.Json(new { error = d.Error }, statusCode: d.Kind.StatusCode());

    await store.AppendAsync($"chore-{choreId}", version, d.Events.Select(ChoreEvents.Encode));   // conflicts if the stream moved
    return Results.Ok();
});
```

**Marten / Wolverine with a Dynamic Consistency Boundary**:

```csharp
[WolverinePost("/households/{householdId:guid}/chores/{choreId:guid}/claim")]
public static async Task<IResult> Claim(Guid householdId, Guid choreId, ClaimChoreRequest req,
    IDocumentSession session, TimeProvider clock, CancellationToken ct)
{
    var boundary = await session.Events.FetchForWritingByTags<ChoreDayState>(Boundary.Chore(choreId), ct);
    var history = boundary.Events.Select(e => e.Data).ToList();                       // IEvent → plain record
    var d = ClaimChoreSlice.Decide(history, new ClaimChore(choreId, req.MemberId), Today(clock));
    if (!d.Accepted) return Results.Problem(detail: d.Error, statusCode: d.Kind.StatusCode());

    foreach (var e in d.Events)
        boundary.AppendOne(session.Events.BuildEvent(e).WithTag(new HouseholdTag(householdId), new ChoreTag(choreId)));
    await session.SaveChangesAsync(ct);                                                 // conflicts if the boundary moved
    return Results.Ok();
}
```

The tags are the endpoint's business, because it knows the ids the boundary is keyed by. When
different events need different tags, give the endpoint one `TagsOf(event)` function. Retry the
whole read → decide → append on a concurrency conflict: `Decide` is pure, so it can run again.
(`FetchForWritingByTags<T>` still wants an aggregate type for its own fetch. The slice ignores
it and folds `history` itself.)

**An app that decides inside its endpoints** can still be specced by writing a thin
`GwtAdapter<TArranged, TResult>`. `Arrange` seeds a fresh in-memory store with the Given, the When
posts to the real endpoint (through a `WebApplicationFactory`, say), and `Interpret` returns what
was appended, with a non-2xx response as the refusal. Moving its decisions into
`Decide(history, cmd)` lets it drop the adapter and use `HistoryChapter`.

## Pending scenarios: a stub that throws `NotBuiltYetException`

Pending comes from the stub, not from a mark in the spec. A slice generated from a plan starts
as a stub that throws `NotBuiltYetException` (in `ItsyBIT.Decisions`, deriving from
`NotImplementedException`, message "not built yet"):

```csharp
public static class ReleaseChoreSlice
{
    public static Decision Decide(IReadOnlyList<object> history, ReleaseChore cmd) =>
        throw new NotBuiltYetException();
}
```

```csharp
Chores.Scenario("A chore can be released")
    .Given(Dishes)
    .When("Release Chore", new ReleaseChore("c-1"), ReleaseChoreSlice.Decide)   // the stub throws
    .Then(Gwt.Event<ChoreReleased>(new { choreId = "c-1" }));
```

- **While the stub throws**, in a When's `Decide` or a ThenView's `Project`, the scenario is
  pending. The harness has no test-framework dependency, so it writes one line to `Console`,
  `pending: <chapter> › <title>: not built yet`, and the Then returns normally. CI and deploys
  are not blocked.
- **With `GWT_RUN_PENDING=1`** (any value but empty or `0`) the exception is rethrown and the
  test fails: red, for the builder.
- **In the export**, a pending scenario appears in the same place as the others, with
  `"pending": true`, `"passing": false` and `"pendingReason": "not built yet"` after `slice`
  (when there is one). `then` is the planned outcome from the spec: `{events: [{type, data}]}`
  (the fields named; `ANY` as `"ANY"`, a predicate as `"(predicate)"`), `{rejected: reason}` or
  `{nothing: true}`, or `{view, value: expected}`.
- **Replace the stub and the scenarios are live.** A real slice that doesn't throw
  `NotBuiltYetException` runs as an ordinary scenario: a wrong result is a `GwtAssertionException`
  and the export has no pending fields. Any other exception, including a plain
  `NotImplementedException`, is an ordinary failure, never pending.
- **Wrapping is looked through, one level, on purpose**: a `TargetInvocationException` whose
  inner exception is a `NotBuiltYetException`, or an `AggregateException` whose inner exceptions
  (flattened) are all `NotBuiltYetException`, is pending too. A wrapper with any other inner
  exception, or a mix, is an ordinary failure.
- **A `NotBuiltYetException` thrown from a helper inside an otherwise built slice keeps that
  scenario pending**, never green: the unfinished part is still unfinished. `GWT_RUN_PENDING=1`
  surfaces it red.
- **Misuse still throws**: Then with no events, ThenView after a When, a Then with no When.

## Exporting the event model

```bash
GWT_EXPORT=/tmp/myapp-gwt dotnet test tests/MyApp.Tests
```

In [Event Book](https://eventbook.itsybit.se), ☰ → Import… reads the files as a book: chapters,
slices, events and scenarios, as the tests ran them. Export one app per folder, and empty the
folder first.

Each spec file writes `<dir>/<SpecFile>.test.json`, with one entry per passing scenario, in
source order, in the shape itsybit-gwt writes too:

```json
[{ "chapter": "Chores", "title": "…", "given": [{ "type": "ChoreCreated", "data": { … } }],
   "when": "Claim Chore", "whenData": { … },
   "then": { "events": [{ "type": "ChoreClaimed", "data": { … } }] },
   "spec":  { "file": "tests/Chores.Tests/ChoresSpecs.cs", "line": 12 },
   "slice": { "type": "Chores.Features.ClaimChoreSlice", "method": "Decide",
              "file": "src/Chores/Features/ClaimChoreSlice.cs", "line": 14 } }]
```

`then` is `{events}`, `{rejected: error}`, `{nothing: true}` or `{view, value}`, and a view's
`when` is `null`. `type` is the event's class name, and `data` is its camelCase JSON with enums
as names. Test classes run in parallel, so the file is rewritten whole, under a lock, after
each passing scenario.

### Where a scenario comes from: `spec` and `slice`

Each scenario also says where it comes from, so Event Book can link it to its spec
and to the slice's code:

- **`spec`**: the file and line of the `Scenario(...)` call. The file is relative to the repo
  root (the first folder up that holds `.git`, a folder or a worktree's file), with forward
  slashes. A deterministic `/_/…` path (`ContinuousIntegrationBuild`, `PathMap`) loses its
  `/_/`. Outside a repo, the path is left as the compiler gave it.
- **`slice`**: the method the When delegate (or ThenView's `read`) really calls, read from the
  delegate's IL. `(h, c) => ClaimChoreSlice.Decide(h, c, Today)` gives
  `ClaimChoreSlice.Decide`; a method group (`CreateChoreSlice.Decide`) is itself; a helper in
  the spec file (`Claim` above) and a nested lambda are followed one level. Calls into the
  spec class, `System.*`, `ItsyBIT.Decisions` and this package don't count, and a method named
  `Decide` (When) or `Project` (ThenView) wins over other calls. `type` is the declaring type's
  full name. `file` and `line` (the method's first sequence point: its `{` in Debug, its first
  statement in Release) come from the slice assembly's portable PDB, next to the dll or
  embedded; without one, `slice` has only `type` and `method`. When nothing qualifies,
  `slice` is left out.

When the delegate doesn't show the slice (it goes through an adapter, a host or a helper in
another file), name it, which wins over what the IL says:

```csharp
Chores.Scenario("Anybody can take a free chore")
    .Slice(typeof(ClaimChoreSlice))          // method defaults to "Decide"; static classes go this way
    .Given(Dishes)
    .When("Claim Chore", input, Host.Claim)
    .Then(…);

Chores.Scenario("…").Slice<ChoreBoard>("Project").Given(…).ThenView(…);   // a non-static type
```

All of this runs only when `GWT_EXPORT` is set.

## Changes

- **1.2.0**: `gwt-beyond` no longer passes over slices without scenarios. It finds the ones no scenario
  names, and lists the refusals in a slice no planned scenario runs, so `--fail-on refusals` stops on
  them: a build that passed on 1.1 can fail. `--plan` can be given more than once.
- **1.1.1**: with `--fail-on`, what stops the build is marked `✖`, and red in a terminal.
- **1.1.0**: `gwt-beyond --fail-on refusals` (or `all`) exits 1 when code no planned scenario reaches is
  listed, so a build can stop on it. Without it nothing changes.
- **1.0.0**: the first public release.
