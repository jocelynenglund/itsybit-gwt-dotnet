using static ItsyBIT.Gwt.Gwt;

namespace ItsyBIT.Gwt.Tests;

/// <summary>The one adapter, used as the convention intends: Given plain events → Decide(history, cmd) → Then.</summary>
[Collection("console")]
public class HistoryAdapterTests
{
    private static readonly HistoryChapter Chores = new("Chores");
    private static readonly DateOnly Today = new(2026, 10, 24);
    private static readonly ChoreCreated Dishes = new("c-1", "Dishes", Cadence.Daily);

    private static Decision Claim(IReadOnlyList<object> history, ClaimChore cmd) => ClaimChoreSlice.Decide(history, cmd, Today);

    [Fact]
    public void The_Given_goes_in_as_the_history_untouched()
    {
        IReadOnlyList<object>? seen = null;
        Chores.Scenario("history").Given(Dishes, new ChoreClaimed("c-1", "Nova", Today))
            .When("Peek", h => { seen = h; return Decision.Nothing; })
            .ThenNothing();
        seen.ShouldBe([Dishes, new ChoreClaimed("c-1", "Nova", Today)]);
    }

    [Fact]
    public void An_accepted_decision_records_its_events() =>
        Chores.Scenario("Anybody can take a free chore")
            .Given(Dishes)
            .When("Claim Chore", new ClaimChore("c-1", "Nova"), Claim)
            .Then(new ChoreClaimed("c-1", "Nova", Today));

    [Fact]
    public void A_refusal_is_its_error_and_its_kind_by_name()
    {
        Chores.Scenario("A chore somebody has taken can't be taken by anybody else that day")
            .Given(Dishes, new ChoreClaimed("c-1", "Nova", Today))
            .When("Claim Chore", new ClaimChore("c-1", "Nils"), Claim)
            .ThenNothing(Errors.Taken, nameof(ErrorKind.Conflict));

        Should.Throw<GwtAssertionException>(() => Chores.Scenario("wrong reason").Given(Dishes, new ChoreClaimed("c-1", "Nova", Today))
            .When("Claim Chore", new ClaimChore("c-1", "Nils"), Claim).ThenNothing("Gone"));
        Should.Throw<GwtAssertionException>(() => Chores.Scenario("wrong kind").Given(Dishes, new ChoreClaimed("c-1", "Nova", Today))
            .When("Claim Chore", new ClaimChore("c-1", "Nils"), Claim).ThenNothing(Errors.Taken, nameof(ErrorKind.NotFound)));
        Should.Throw<GwtAssertionException>(() => Chores.Scenario("refused, expected events").Given(Dishes, new ChoreClaimed("c-1", "Nova", Today))
            .When("Claim Chore", new ClaimChore("c-1", "Nils"), Claim).Then(Event<ChoreClaimed>(new { })));
    }

    [Fact]
    public void A_claim_lasts_for_its_day() =>
        Chores.Scenario("Yesterday's claim doesn't stop anybody today")
            .Given(Dishes, new ChoreClaimed("c-1", "Nova", Today.AddDays(-1)))
            .When("Claim Chore", new ClaimChore("c-1", "Nils"), Claim)
            .Then(new ChoreClaimed("c-1", "Nils", Today));

    [Fact]
    public void Accepted_with_no_events_records_nothing() =>
        Chores.Scenario("Taking a chore you already hold changes nothing")
            .Given(Dishes, new ChoreClaimed("c-1", "Nova", Today))
            .When("Claim Chore", new ClaimChore("c-1", "Nova"), Claim)
            .ThenNothing();

    [Fact]
    public void A_bare_ThenNothing_fails_on_a_refusal()
    {
        var ex = Should.Throw<GwtAssertionException>(() => Chores.Scenario("refused is not no change")
            .When("Create Chore", h => CreateChoreSlice.Decide(h, new CreateChore("c-1", " ", Cadence.Daily)))
            .ThenNothing());
        ex.Message.ShouldContain($"expected accepted with no change, refused: \"{Errors.NameRequired}\". If the refusal is intended, assert it: ThenNothing(\"{Errors.NameRequired}\")");
    }

    [Fact]
    public void A_bare_ThenNothing_still_passes_when_accepted_with_no_events() =>
        Chores.Scenario("accepted, no change")
            .Given(Dishes, new ChoreClaimed("c-1", "Nova", Today))
            .When("Claim Chore", new ClaimChore("c-1", "Nova"), Claim)
            .ThenNothing();

    [Fact]
    public void ThenNothing_with_a_reason_still_passes_on_that_refusal() =>
        Chores.Scenario("refused with a reason")
            .When("Create Chore", h => CreateChoreSlice.Decide(h, new CreateChore("c-1", " ", Cadence.Daily)))
            .ThenNothing(Errors.NameRequired);

    [Fact]
    public void ThenNothing_with_a_reason_needs_a_refusal() =>
        Should.Throw<GwtAssertionException>(() => Chores.Scenario("no change is not a refusal")
            .Given(Dishes, new ChoreClaimed("c-1", "Nova", Today))
            .When("Claim Chore", new ClaimChore("c-1", "Nova"), Claim)
            .ThenNothing(Errors.Taken));

    [Fact]
    public void A_refusal_that_also_wrote_events_fails_ThenNothing() =>
        Should.Throw<GwtAssertionException>(() => Chores.Scenario("wrote and refused")
            .When("X", _ => new Decision([new ChoreCreated("c-9", "Oops", Cadence.Daily)], "No", ErrorKind.Invalid))
            .ThenNothing("No"));

    [Fact]
    public void The_old_style_When_without_input_still_works() =>
        Chores.Scenario("A chore needs a name")
            .When("Create Chore", h => CreateChoreSlice.Decide(h, new CreateChore("c-1", " ", Cadence.Daily)))
            .ThenNothing(Errors.NameRequired, "Invalid");

    [Fact]
    public void A_When_is_required() =>
        Should.Throw<InvalidOperationException>(() => Chores.Scenario("no when").Given(Dishes).ThenNothing());

    // ── an app's own decision type ───────────────────────────────────────────

    /// <summary>An app that still has its own decision type plugs in with one line.</summary>
    private sealed record OwnDecision(bool Ok, IReadOnlyList<object> Events, string? Why);

    private sealed class OwnChapter(string name)
        : HistoryChapter<OwnDecision>(name, d => d.Ok ? Outcome.Recorded(d.Events) : Outcome.Refused(d.Why!, "Own"));

    [Fact]
    public void An_app_decision_type_plugs_in_through_HistoryChapter_of_T()
    {
        var own = new OwnChapter("Own");
        own.Scenario("ok").When("X", _ => new OwnDecision(true, [Dishes], null)).Then(Dishes);
        own.Scenario("no").When("X", _ => new OwnDecision(false, [], "Nope")).ThenNothing("Nope", "Own");
    }
}
