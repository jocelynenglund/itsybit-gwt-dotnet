using ItsyBIT.Decisions;
using System.Collections;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ItsyBIT.Gwt;

// Given / When / Then for event-sourced slices — the .NET twin of itsybit-gwt (npm).
//
//   static readonly HistoryChapter GuestWishes = new("Guest wishes");
//
//   [Fact] public void A_guest_promises_a_wish() =>
//       GuestWishes.Scenario("A guest promises a wish")
//           .Given(TestParty.Created, Lego)
//           .When("Promise Wish", new PromiseWishCommand("w-1", "Elsa"), (h, cmd) => PromiseWish.Decide(h, cmd, Now))
//           .Then(Gwt.Event<WishPromised>(new { wishId = "w-1", promisedBy = "Elsa", promisedAt = Gwt.ANY }));
//
// Each scenario arranges its Given events through an adapter (HistoryChapter: the raw history
// for a pure Decide(history, command) returning a Decision; or an app's own GwtAdapter), runs
// the real command and compares what it
// produced: a typed record must match whole; Gwt.Event(...) checks only the fields named,
// and Gwt.ANY matches any value. .ThenNothing(reason) is a command that produces nothing —
// refused (reason = the refusal text) or no change. .ThenView(name, read, expected) checks a
// read model built from the Given events instead of a command.
//
// A bare .ThenNothing() means "accepted, no change" and fails when the command was
// refused ("expected accepted with no change, refused: "<reason>""). Check a refusal with
// .ThenNothing(reason, kind).
//
// Pending comes from the stub, not from a mark in the spec: while a slice still throws
// NotBuiltYetException (what a generated stub does), its scenarios are pending. The failure is
// not one: "pending: <chapter> › <title>: not built yet" goes to Console and the Then returns
// normally, so CI and deploys are never blocked. With GWT_RUN_PENDING=1 (any value but empty or
// "0") the exception is rethrown and the scenario is red. Any other exception, or a wrong result
// from a real slice, is an ordinary failure; once the stub is replaced the scenarios are live.
// Misuse (Then with no events, ThenView after When, no When) still throws. A pending scenario is
// exported with "pending": true, "passing": false and "pendingReason": "not built yet", and
// `then` is the PLANNED outcome from the spec (ANY as "ANY", a predicate as "(predicate)").
//
// With GWT_EXPORT=<dir>, each test file writes its scenarios — with the events really
// produced, the spec's file and line and the slice method the When calls — to
// <dir>/<File>.test.json, in gwt.mjs's shape. Nothing here knows a store,
// a test framework or an app: failures throw GwtAssertionException.

public static class Gwt
{
    /// <summary>Matches any value (generated ids, timestamps).</summary>
    public static readonly object ANY = new AnyValue();

    /// <summary>An expected event checked by the fields named only (camelCase or PascalCase names).</summary>
    public static ExpectedEvent Event(string type, object fields) => new(type, fields);

    /// <summary>An expected event of record type <typeparamref name="T"/>, checked by the fields named only.</summary>
    public static ExpectedEvent Event<T>(object fields) => new(typeof(T).Name, fields);

    /// <summary>A field that must satisfy a predicate on its JSON value.</summary>
    public static Func<JsonElement, bool> Where(Func<JsonElement, bool> predicate) => predicate;

    /// <summary>
    /// The JSON every event, whenData, view and expected value goes through: camelCase (web
    /// defaults) and enums as their names, so the model reads <c>"Daily"</c>, not <c>2</c>.
    /// Adapters overriding <see cref="GwtAdapter{TArranged,TResult}.DataOf"/> should use it too.
    /// </summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly AsyncLocal<bool?> RunPendingOverride = new();

    /// <summary>True for GWT_RUN_PENDING set to anything but empty or "0": pending scenarios run red.</summary>
    internal static bool IsRunPending(string? value) => !string.IsNullOrEmpty(value) && value != "0";

    internal static bool RunPending =>
        RunPendingOverride.Value ?? IsRunPending(Environment.GetEnvironmentVariable("GWT_RUN_PENDING"));

    /// <summary>For tests of the harness: forces GWT_RUN_PENDING on or off for the current flow, until disposed.</summary>
    internal static IDisposable RunPendingForThisTest(bool on)
    {
        var before = RunPendingOverride.Value;
        RunPendingOverride.Value = on;
        return new Restore(() => RunPendingOverride.Value = before);
    }

    private sealed class Restore(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    private sealed class AnyValue
    {
        public override string ToString() => "ANY";
    }

    internal static bool IsAny(object? value) => value is AnyValue;
}

public sealed record ExpectedEvent(string Type, object Fields);

/// <summary>What a When produced: the events, or why it refused.</summary>
public sealed record Outcome(IReadOnlyList<object> Events, string? Rejected = null, string? RejectionKind = null)
{
    public static Outcome Recorded(IEnumerable<object> events) => new(events.ToList());
    public static Outcome Refused(string reason, string? kind = null) => new([], reason, kind);
}

/// <summary>
/// How a scenario runs. <c>Arrange</c> turns the Given events into what the When delegate
/// receives (the raw history, for <see cref="HistoryChapter"/>; a seeded store behind the real
/// host, for an endpoint adapter); <c>Interpret</c> turns what the When returned into an <see cref="Outcome"/>.
/// </summary>
public abstract class GwtAdapter<TArranged, TResult>
{
    public abstract TArranged Arrange(IReadOnlyList<object> given);
    public abstract Outcome Interpret(TResult result);

    /// <summary>The event's name in the model: the record's class name by default.</summary>
    public virtual string TypeOf(object e) => e.GetType().Name;

    /// <summary>The event's payload as JSON: camelCase of the record by default.</summary>
    public virtual JsonElement DataOf(object e) => JsonSerializer.SerializeToElement(e, e.GetType(), Gwt.Json);
}

/// <summary>A feature area — the model's chapter. Keep one per test class as a static field.</summary>
public class Chapter<TArranged, TResult>(string name, GwtAdapter<TArranged, TResult> adapter)
{
    public string Name => name;

    public Scenario<TArranged, TResult> Scenario(
        string title, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0) =>
        new(name, adapter, title, file, line);
}

public sealed class Scenario<TArranged, TResult>
{
    private readonly string _chapter;
    private readonly GwtAdapter<TArranged, TResult> _adapter;
    private readonly string _title;
    private readonly string _file;
    private readonly int _line;
    private IReadOnlyList<object> _given = [];
    private string? _command;
    private Func<TArranged, TResult>? _act;
    private JsonNode? _whenData;
    private Delegate? _source;          // the delegate the spec wrote, read for the slice it calls
    private string _sourceKind = "Decide";
    private (Type Type, string Method)? _slice;

    internal Scenario(string chapter, GwtAdapter<TArranged, TResult> adapter, string title, string file, int line)
    {
        _chapter = chapter;
        _adapter = adapter;
        _title = title;
        _file = file;
        _line = line;
    }

    /// <summary>The history, in order. Lists of events are flattened, so <c>Given(Base, extra)</c> works.</summary>
    public Scenario<TArranged, TResult> Given(params object[] events)
    {
        _given = Flatten(events).ToList();
        return this;
    }

    public Scenario<TArranged, TResult> Given(IEnumerable<object> events) => Given([.. events]);

    /// <summary><paramref name="command"/> is the command's name in the model ("Promise Wish").</summary>
    public Scenario<TArranged, TResult> When(string command, Func<TArranged, TResult> act)
    {
        _command = command;
        _act = act;
        _whenData = null;
        _source = act;
        _sourceKind = "Decide";
        return this;
    }

    /// <summary>
    /// The same, with the command's input: <paramref name="input"/> (the command record, or just the
    /// fields a user gives it) is exported as <c>whenData</c>, camelCase, so the model shows the When's values.
    /// <c>.When("Promise Wish", new PromiseWishCommand("w-1", "Elsa"), (h, cmd) => PromiseWish.Decide(cmd, h, now))</c>
    /// </summary>
    public Scenario<TArranged, TResult> When<TInput>(string command, TInput input, Func<TArranged, TInput, TResult> act)
        where TInput : notnull
    {
        _command = command;
        _act = arranged => act(arranged, input);
        _whenData = JsonSerializer.SerializeToNode(input, input.GetType(), Gwt.Json);
        _source = act;
        _sourceKind = "Decide";
        return this;
    }

    /// <summary>
    /// The slice this scenario specs, when the When / ThenView delegate doesn't show it (it goes
    /// through a helper, an adapter or a host). Wins over the slice read from the delegate.
    /// </summary>
    public Scenario<TArranged, TResult> Slice<T>(string method = "Decide") => Slice(typeof(T), method);

    /// <inheritdoc cref="Slice{T}(string)"/>
    public Scenario<TArranged, TResult> Slice(Type type, string method = "Decide")
    {
        _slice = (type, method);
        return this;
    }

    /// <summary>The command produced exactly these events, in order.</summary>
    public void Then(params object[] expected)
    {
        if (expected.Length == 0) throw new ArgumentException("Then needs events — use ThenNothing for none.");
        RequireWhen();
        Conclude(() =>
        {
            var outcome = Run();
            if (outcome.Rejected is not null)
                Fail($"expected:\n  {Show(expected)}\nrefused: {outcome.Rejected}");

            var recorded = outcome.Events;
            var ok = recorded.Count == expected.Length
                     && expected.Select((e, i) => MatchesEvent(recorded[i], e)).All(m => m);
            if (!ok) Fail($"expected:\n  {Show(expected)}\nrecorded:\n  {Show(recorded)}");

            return new JsonObject { ["events"] = Events(recorded) };
        }, () => new JsonObject
        {
            ["events"] = new JsonArray(expected.Select(e => (JsonNode)(e switch
            {
                ExpectedEvent x => new JsonObject { ["type"] = x.Type, ["data"] = Planned(x.Fields) },
                _ => new JsonObject { ["type"] = _adapter.TypeOf(e), ["data"] = JsonNode.Parse(_adapter.DataOf(e).GetRawText()) },
            })).ToArray()),
        });
    }

    /// <summary>
    /// The command produced no events. Bare, it means accepted with no change and FAILS on a refusal
    /// (pass the reason to expect one). With a reason, it must have been refused with exactly
    /// that text (and that kind, when given).
    /// </summary>
    public void ThenNothing(string? reason = null, string? kind = null)
    {
        RequireWhen();
        Conclude(() =>
        {
            var outcome = Run();
            if (outcome.Events.Count > 0)
                Fail($"expected nothing{(reason is null ? "" : $" ({reason})")}, recorded:\n  {Show(outcome.Events)}");
            if (reason is null && outcome.Rejected is not null)
                Fail($"expected accepted with no change, refused: \"{outcome.Rejected}\". If the refusal is intended, assert it: ThenNothing(\"{outcome.Rejected}\")");
            if (reason is not null && outcome.Rejected != reason)
                Fail($"expected refusal \"{reason}\", got {(outcome.Rejected is null ? "no refusal (accepted, no change)" : $"\"{outcome.Rejected}\"")}");
            if (kind is not null && outcome.RejectionKind != kind)
                Fail($"expected refusal kind {kind}, got {outcome.RejectionKind ?? "none"}");

            return outcome.Rejected is not null
                ? new JsonObject { ["rejected"] = outcome.Rejected }
                : new JsonObject { ["nothing"] = true };
        }, () => reason is not null
            ? new JsonObject { ["rejected"] = reason }
            : new JsonObject { ["nothing"] = true });
    }

    /// <summary>
    /// A read model: what <paramref name="read"/> shows after the Given events. An anonymous
    /// object (or Gwt.ANY inside one) checks only the fields named; anything else must match whole.
    /// </summary>
    public void ThenView<T>(string view, Func<IReadOnlyList<object>, T> read, object? expected)
    {
        if (_command is not null) throw new InvalidOperationException("ThenView reads the Given events; drop the When.");
        _source = read;
        _sourceKind = "Project";
        Conclude(() =>
        {
            var value = read(_given);
            var actual = JsonSerializer.SerializeToElement(value, Gwt.Json);
            if (!Matches(actual, expected))
                Fail($"{view}: expected\n  {Describe(expected)}\nshows\n  {actual.GetRawText()}");

            return new JsonObject { ["view"] = view, ["value"] = JsonNode.Parse(actual.GetRawText()) };
        }, () => new JsonObject { ["view"] = view, ["value"] = Planned(expected) });
    }

    // ── running ──────────────────────────────────────────────────────────────

    private void RequireWhen()
    {
        if (_act is null || _command is null) throw new InvalidOperationException($"\"{_title}\" has no When.");
    }

    // Runs the check and records what really happened. If the slice throws NotBuiltYetException the
    // scenario is pending: its planned outcome is recorded (not passing), then it either rethrows
    // (GWT_RUN_PENDING) or says so on Console.
    private void Conclude(Func<JsonObject> check, Func<JsonObject> planned)
    {
        JsonObject then;
        try { then = check(); }
        catch (Exception e) when (BuiltYet(e) is { } notBuilt)
        {
            Record(planned(), pendingReason: notBuilt.Message);
            if (Gwt.RunPending) throw;
            Console.WriteLine($"pending: {_chapter} › {_title}: {notBuilt.Message}");
            return;
        }
        Record(then);
    }

    // The NotBuiltYetException behind e, looking through one level of wrapping on purpose: a
    // TargetInvocationException (reflection) or an AggregateException (tasks) whose causes are all
    // NotBuiltYetException. Anything else is an ordinary failure.
    private static NotBuiltYetException? BuiltYet(Exception e) => e switch
    {
        NotBuiltYetException n => n,
        System.Reflection.TargetInvocationException { InnerException: NotBuiltYetException n } => n,
        AggregateException a when a.Flatten().InnerExceptions is { Count: > 0 } inner
            && inner.All(x => x is NotBuiltYetException) => (NotBuiltYetException)inner[0],
        _ => null,
    };

    // An expected value as the model shows it: ANY -> "ANY", a predicate -> "(predicate)".
    private static JsonNode? Planned(object? expected)
    {
        if (Gwt.IsAny(expected)) return "ANY";
        if (expected is Func<JsonElement, bool>) return "(predicate)";
        if (expected is JsonElement je) return JsonNode.Parse(je.GetRawText());
        if (expected is IDictionary<string, object?> dict)
            return new JsonObject(dict.Select(kv => KeyValuePair.Create(kv.Key, Planned(kv.Value))));
        if (expected is not null && IsAnonymous(expected.GetType()))
            return new JsonObject(expected.GetType().GetProperties().Select(p =>
                KeyValuePair.Create(Gwt.Json.PropertyNamingPolicy?.ConvertName(p.Name) ?? p.Name, Planned(p.GetValue(expected)))));
        if (expected is IEnumerable list and not string && NeedsElementwise(list))
            return new JsonArray(list.Cast<object?>().Select(Planned).ToArray());
        return JsonSerializer.SerializeToNode(expected, Gwt.Json);
    }

    private Outcome Run()
    {
        if (_act is null || _command is null) throw new InvalidOperationException($"\"{_title}\" has no When.");
        return _adapter.Interpret(_act(_adapter.Arrange(_given)));
    }

    private void Record(JsonObject then, string? pendingReason = null)
    {
        if (GwtExport.Directory is null) return;   // nothing below runs unless exporting
        var entry = new JsonObject
        {
            ["chapter"] = _chapter,
            ["title"] = _title,
            ["given"] = Events(_given),
            ["when"] = _command,
        };
        if (_whenData is not null) entry["whenData"] = _whenData.DeepClone();
        entry["then"] = then;
        entry["spec"] = new JsonObject { ["file"] = GwtSource.RepoRelative(_file), ["line"] = _line };
        var slice = _slice is { } s ? GwtSource.Explicit(s.Type, s.Method) : GwtSource.Detect(_source, _sourceKind, _file);
        if (slice is not null) entry["slice"] = slice.ToJson();
        if (pendingReason is not null)
        {
            entry["pending"] = true;
            entry["passing"] = false;
            entry["pendingReason"] = pendingReason;
        }
        GwtExport.Record(_file, _line, _title, entry);
    }

    private JsonArray Events(IEnumerable<object> events) =>
        new(events.Select(e => (JsonNode)new JsonObject
        {
            ["type"] = _adapter.TypeOf(e),
            ["data"] = JsonNode.Parse(_adapter.DataOf(e).GetRawText()),
        }).ToArray());

    private static IEnumerable<object> Flatten(IEnumerable<object> items)
    {
        foreach (var item in items)
        {
            if (item is IEnumerable<object> list)
                foreach (var inner in Flatten(list)) yield return inner;
            else
                yield return item;
        }
    }

    // ── matching ─────────────────────────────────────────────────────────────

    private bool MatchesEvent(object actual, object expected) => expected switch
    {
        ExpectedEvent e => _adapter.TypeOf(actual) == e.Type && Matches(_adapter.DataOf(actual), e.Fields),
        _ => _adapter.TypeOf(actual) == _adapter.TypeOf(expected)
             && JsonElement.DeepEquals(_adapter.DataOf(actual), _adapter.DataOf(expected)),
    };

    internal static bool Matches(JsonElement actual, object? expected)
    {
        if (Gwt.IsAny(expected)) return true;
        if (expected is Func<JsonElement, bool> predicate) return predicate(actual);
        if (expected is JsonElement je) return JsonElement.DeepEquals(actual, je);

        if (expected is IDictionary<string, object?> dict)
            return actual.ValueKind == JsonValueKind.Object && dict.All(kv => Field(actual, kv.Key, kv.Value));
        if (expected is not null && IsAnonymous(expected.GetType()))
            return actual.ValueKind == JsonValueKind.Object && expected.GetType().GetProperties()
                .All(p => Field(actual, p.Name, p.GetValue(expected)));
        if (expected is IEnumerable list and not string && NeedsElementwise(list))
        {
            if (actual.ValueKind != JsonValueKind.Array) return false;
            var items = list.Cast<object?>().ToList();
            return actual.GetArrayLength() == items.Count
                   && actual.EnumerateArray().Select((a, i) => Matches(a, items[i])).All(m => m);
        }

        return JsonElement.DeepEquals(actual, JsonSerializer.SerializeToElement(expected, Gwt.Json));
    }

    private static bool Field(JsonElement obj, string name, object? expected)
    {
        var camel = name.Length > 0 ? char.ToLowerInvariant(name[0]) + name[1..] : name;
        if (obj.TryGetProperty(camel, out var value) || obj.TryGetProperty(name, out value))
            return Matches(value, expected);
        return false;
    }

    // A list compared item by item when it holds anything that isn't a plain value.
    private static bool NeedsElementwise(IEnumerable list) =>
        list.Cast<object?>().Any(i => Gwt.IsAny(i) || i is Func<JsonElement, bool> || (i is not null && IsAnonymous(i.GetType()))
                                      || i is IDictionary<string, object?>);

    // Not IsGenericType: `new { }` compiles to a non-generic anonymous type, and must match too.
    private static bool IsAnonymous(Type t) =>
        t.Name.Contains("AnonymousType") && Attribute.IsDefined(t, typeof(CompilerGeneratedAttribute));

    // ── messages ─────────────────────────────────────────────────────────────

    private string Show(IEnumerable<object> events)
    {
        var lines = events.Select(e => e switch
        {
            ExpectedEvent x => $"{x.Type} {Describe(x.Fields)}",
            _ => $"{_adapter.TypeOf(e)} {_adapter.DataOf(e).GetRawText()}",
        }).ToList();
        return lines.Count == 0 ? "(nothing)" : string.Join("\n  ", lines);
    }

    private static string Describe(object? expected)
    {
        if (Gwt.IsAny(expected)) return "ANY";
        if (expected is Func<JsonElement, bool>) return "(predicate)";
        if (expected is not null && IsAnonymous(expected.GetType()))
            return "{ " + string.Join(", ", expected.GetType().GetProperties().Select(p => $"{p.Name}: {Describe(p.GetValue(expected))}")) + " }";
        if (expected is IEnumerable list and not string && NeedsElementwise(list))
            return "[" + string.Join(", ", list.Cast<object?>().Select(Describe)) + "]";
        try { return JsonSerializer.Serialize(expected, Gwt.Json); }
        catch (NotSupportedException) { return expected?.ToString() ?? "null"; }
    }

    private void Fail(string message) => throw new GwtAssertionException($"{_chapter} › {_title}\n{message}");
}

public sealed class GwtAssertionException(string message) : Exception(message);
