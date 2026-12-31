using ItsyBIT.Decisions;

namespace ItsyBIT.Gwt;

/// <summary>
/// The one adapter, for the one convention: events, commands and state are plain classes, and a
/// slice decides with a pure <c>Decide(history, command, …)</c> returning a decision. The Given
/// events go in as the history, untouched; the decision comes back as its events or its refusal
/// through <paramref name="interpret"/>.
/// </summary>
public class HistoryAdapter<TDecision>(Func<TDecision, Outcome> interpret) : GwtAdapter<IReadOnlyList<object>, TDecision>
{
    public override IReadOnlyList<object> Arrange(IReadOnlyList<object> given) => given;

    public override Outcome Interpret(TDecision result) => interpret(result);
}

/// <summary>
/// A chapter of slices that return a <see cref="Decision"/>:
/// <code>
/// static readonly HistoryChapter Wishes = new("Guest wishes");
///
/// Wishes.Scenario("A guest promises a wish")
///     .Given(Created, Lego)
///     .When("Promise Wish", new PromiseWish("w-1", "Elsa"), (history, cmd) => PromiseWishSlice.Decide(history, cmd, Now))
///     .Then(new WishPromised("w-1", "Elsa", Now));
/// </code>
/// A refusal reads as its <see cref="Decision.Error"/>, with its <see cref="Decision.Kind"/> name as the kind.
/// </summary>
public class HistoryChapter(string name) : HistoryChapter<Decision>(name, Read)
{
    /// <summary>A <see cref="Decision"/> as an <see cref="Outcome"/>. Events on a refusal are kept, so the spec fails.</summary>
    public static Outcome Read(Decision d) =>
        d.Accepted ? Outcome.Recorded(d.Events) : new Outcome(d.Events, d.Error, d.Kind.ToString());
}

/// <summary>
/// The same adapter for an app with its own decision type (on the way to <see cref="Decision"/>):
/// <c>class ShopChapter(string name) : HistoryChapter&lt;MyDecision&gt;(name, d => …);</c>
/// </summary>
public class HistoryChapter<TDecision>(string name, Func<TDecision, Outcome> interpret)
    : Chapter<IReadOnlyList<object>, TDecision>(name, new HistoryAdapter<TDecision>(interpret));
