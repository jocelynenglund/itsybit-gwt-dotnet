namespace ItsyBIT.Decisions;

/// <summary>
/// What a command slice decides: the events to append (none = accepted, nothing changed), or why not.
///
/// <para>Every command slice is a pure function over plain objects, whatever the store:</para>
/// <code>
/// public static Decision Decide(IReadOnlyList&lt;object&gt; history, PromiseWish command, DateTimeOffset now)
/// {
///     var wish = WishState.From(history);
///     if (wish.PromisedBy is not null) return Decision.Conflict(Errors.AlreadyPromised);
///     return Decision.Accept(new WishPromised(command.WishId, command.By, now));
/// }
/// </code>
/// <para>The endpoint loads the history, calls Decide, appends <see cref="Events"/> or answers the
/// refusal (<see cref="Kind"/> maps to an HTTP status). Specs call Decide directly.</para>
/// </summary>
public sealed record Decision(IReadOnlyList<object> Events, string? Error, ErrorKind Kind)
{
    /// <summary>Not refused. It may still record nothing (<see cref="Events"/> empty): a double tap, an unchanged save.</summary>
    public bool Accepted => Error is null;

    /// <summary>Accepted, with these events to append (none = nothing changed).</summary>
    public static Decision Accept(params object[] events) => new(events, null, ErrorKind.None);

    /// <summary>Accepted, with these events to append.</summary>
    public static Decision Accept(IEnumerable<object> events) => new(events.ToList(), null, ErrorKind.None);

    /// <summary>Accepted, and nothing changed.</summary>
    public static Decision Nothing { get; } = new([], null, ErrorKind.None);

    /// <summary>Refused with <paramref name="error"/>, of kind <paramref name="kind"/> (Invalid when not said).</summary>
    public static Decision Reject(string error, ErrorKind kind = ErrorKind.Invalid) =>
        kind == ErrorKind.None ? throw new ArgumentException("A refusal needs a kind other than None.", nameof(kind)) : new([], error, kind);

    /// <summary>The command itself is bad (empty title, bad id, too long) — 400.</summary>
    public static Decision Invalid(string error) => Reject(error, ErrorKind.Invalid);

    /// <summary>The caller may not do that — 403.</summary>
    public static Decision Forbidden(string error) => Reject(error, ErrorKind.Forbidden);

    /// <summary>What the command is about doesn't exist — 404.</summary>
    public static Decision NotFound(string error) => Reject(error, ErrorKind.NotFound);

    /// <summary>The current state forbids it (already taken, already closed) — 409.</summary>
    public static Decision Conflict(string error) => Reject(error, ErrorKind.Conflict);
}

/// <summary>Why a decision was refused; each maps to one HTTP status.</summary>
public enum ErrorKind { None, Invalid, Forbidden, NotFound, Conflict }

public static class ErrorKindExtensions
{
    /// <summary>The HTTP status a refusal of this kind answers with (200 for None).</summary>
    public static int StatusCode(this ErrorKind kind) => kind switch
    {
        ErrorKind.None => 200,
        ErrorKind.Forbidden => 403,
        ErrorKind.NotFound => 404,
        ErrorKind.Conflict => 409,
        _ => 400,
    };
}

/// <summary>
/// What a generated slice stub throws until the real slice is written. The Given/When/Then harness
/// treats it as "pending": the scenarios aren't failures (unless GWT_RUN_PENDING=1) and are exported as
/// not passing yet. Replace the stub and the scenarios are live.
/// <code>public static Decision Decide(IReadOnlyList&lt;object&gt; history, ReleaseChore command) =&gt; throw new NotBuiltYetException();</code>
/// </summary>
public sealed class NotBuiltYetException : NotImplementedException
{
    public NotBuiltYetException() : base("not built yet") { }
    public NotBuiltYetException(string message) : base(message) { }
}
