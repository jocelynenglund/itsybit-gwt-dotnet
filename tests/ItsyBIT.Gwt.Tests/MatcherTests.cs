using static ItsyBIT.Gwt.Gwt;

namespace ItsyBIT.Gwt.Tests;

/// <summary>The Then matcher: typed records whole, Gwt.Event by the fields named, ANY, predicates, enums.</summary>
public class MatcherTests
{
    private static readonly HistoryChapter Chores = new("Chores");
    private static readonly DateOnly Today = new(2026, 10, 24);
    private static readonly ChoreCreated Dishes = new("c-1", "Dishes", Cadence.Daily);

    private static Scenario<IReadOnlyList<object>, Decision> Recording(params object[] events) =>
        Chores.Scenario("records").Given(Dishes).When("Record", _ => Decision.Accept(events));

    [Fact]
    public void A_typed_record_must_match_whole() =>
        Should.Throw<GwtAssertionException>(() =>
            Recording(new ChoreClaimed("c-1", "Nova", Today)).Then(new ChoreClaimed("c-1", "Nils", Today)));

    [Fact]
    public void A_typed_record_that_matches_passes() =>
        Recording(new ChoreClaimed("c-1", "Nova", Today)).Then(new ChoreClaimed("c-1", "Nova", Today));

    [Fact]
    public void Gwt_Event_checks_only_the_fields_named() =>
        Recording(new ChoreCreated("c-2", "Bins", Cadence.Weekly)).Then(Event<ChoreCreated>(new { name = "Bins" }));

    [Fact]
    public void Gwt_Event_takes_PascalCase_names_too() =>
        Recording(new ChoreCreated("c-2", "Bins", Cadence.Weekly)).Then(Event<ChoreCreated>(new { Name = "Bins" }));

    [Fact]
    public void Gwt_Event_fails_on_a_named_field_that_differs() =>
        Should.Throw<GwtAssertionException>(() =>
            Recording(new ChoreCreated("c-2", "Bins", Cadence.Weekly)).Then(Event<ChoreCreated>(new { name = "Dishes" })));

    [Fact]
    public void Gwt_Event_fails_on_the_wrong_type() =>
        Should.Throw<GwtAssertionException>(() =>
            Recording(new ChoreCreated("c-2", "Bins", Cadence.Weekly)).Then(Event<ChoreClaimed>(new { name = "Bins" })));

    [Fact]
    public void A_field_the_event_lacks_fails() =>
        Should.Throw<GwtAssertionException>(() =>
            Recording(new ChoreCreated("c-2", "Bins", Cadence.Weekly)).Then(Event<ChoreCreated>(new { colour = ANY })));

    [Fact]
    public void An_empty_expected_object_matches_any_event_of_that_type()
    {
        Recording(new ChoreClaimed("c-1", "Nova", Today)).Then(Event("ChoreClaimed", new { }));
        Recording(new ChoreClaimed("c-1", "Nova", Today)).Then(Event<ChoreClaimed>(new { }));
        Should.Throw<GwtAssertionException>(() => Recording(new ChoreClaimed("c-1", "Nova", Today)).Then(Event("ChoreReleased", new { })));
    }

    [Fact]
    public void ANY_matches_any_value() =>
        Recording(new ChoreClaimed("c-1", "Nova", Today)).Then(Event<ChoreClaimed>(new { choreId = ANY, by = "Nova", on = ANY }));

    [Fact]
    public void Where_checks_a_field_with_a_predicate()
    {
        Recording(new ChoreClaimed("c-1", "Nova", Today)).Then(Event<ChoreClaimed>(new { by = Where(j => j.GetString()!.StartsWith('N')) }));
        Should.Throw<GwtAssertionException>(() =>
            Recording(new ChoreClaimed("c-1", "Nova", Today)).Then(Event<ChoreClaimed>(new { by = Where(j => j.GetString() == "Nils") })));
    }

    [Fact]
    public void Non_string_values_compare_as_json() =>
        Recording(new ChoreClaimed("c-1", "Nova", Today)).Then(Event<ChoreClaimed>(new { on = Today }));

    [Fact]
    public void An_expected_enum_matches_the_recorded_enum() =>
        Recording(new ChoreCreated("c-2", "Bins", Cadence.Weekly)).Then(Event<ChoreCreated>(new { cadence = Cadence.Weekly }));

    [Fact]
    public void Enums_are_compared_by_name()
    {
        Recording(new ChoreCreated("c-2", "Bins", Cadence.Weekly)).Then(Event<ChoreCreated>(new { cadence = "Weekly" }));
        Should.Throw<GwtAssertionException>(() =>
            Recording(new ChoreCreated("c-2", "Bins", Cadence.Weekly)).Then(Event<ChoreCreated>(new { cadence = Cadence.Daily })));
        Should.Throw<GwtAssertionException>(() =>
            Recording(new ChoreCreated("c-2", "Bins", Cadence.Weekly)).Then(Event<ChoreCreated>(new { cadence = 1 })));
    }

    [Fact]
    public void The_events_must_be_exactly_these_in_order()
    {
        var two = new object[] { new ChoreClaimed("c-1", "Nova", Today), new ChoreReleased("c-1", "Nova", Today) };
        Recording(two).Then(Event<ChoreClaimed>(new { }), Event<ChoreReleased>(new { }));
        Should.Throw<GwtAssertionException>(() => Recording(two).Then(Event<ChoreReleased>(new { }), Event<ChoreClaimed>(new { })));
        Should.Throw<GwtAssertionException>(() => Recording(two).Then(Event<ChoreClaimed>(new { })));
    }

    [Fact]
    public void Then_needs_events() =>
        Should.Throw<ArgumentException>(() => Recording().Then());

    [Fact]
    public void ThenNothing_fails_when_something_was_recorded() =>
        Should.Throw<GwtAssertionException>(() => Recording(new ChoreClaimed("c-1", "Nova", Today)).ThenNothing());

    [Fact]
    public void A_failure_names_the_chapter_and_scenario_and_shows_both_sides()
    {
        var ex = Should.Throw<GwtAssertionException>(() =>
            Recording(new ChoreClaimed("c-1", "Nova", Today)).Then(Event<ChoreClaimed>(new { by = "Nils", on = ANY })));
        ex.Message.ShouldStartWith("Chores › records");
        ex.Message.ShouldContain("ChoreClaimed { by: \"Nils\", on: ANY }");
        ex.Message.ShouldContain("ChoreClaimed {\"choreId\":\"c-1\",\"by\":\"Nova\",\"on\":\"2026-10-24\"}");
    }

    // ── ThenView ─────────────────────────────────────────────────────────────

    [Fact]
    public void ThenView_checks_nested_objects_and_lists_by_the_fields_named() =>
        Chores.Scenario("The board lists chores")
            .Given(Dishes, new ChoreCreated("c-2", "Bins", Cadence.Weekly))
            .ThenView("Chore Board", h => ChoreBoard.Project(h, Today), new
            {
                chores = new[] { new { name = "Dishes", cadence = Cadence.Daily }, new { name = "Bins", cadence = Cadence.Weekly } },
            });

    [Fact]
    public void ThenView_with_an_empty_object_only_needs_an_object()
    {
        Chores.Scenario("The board is an object").Given(Dishes).ThenView("Chore Board", h => ChoreBoard.Project(h, Today), new { });
        Should.Throw<GwtAssertionException>(() => Chores.Scenario("count").Given(Dishes).ThenView("Count", h => h.Count, new { }));
    }

    [Fact]
    public void ThenView_fails_on_a_list_of_the_wrong_length() =>
        Should.Throw<GwtAssertionException>(() =>
            Chores.Scenario("The board lists chores").Given(Dishes)
                .ThenView("Chore Board", h => ChoreBoard.Project(h, Today), new { chores = new[] { new { }, new { } } }));

    [Fact]
    public void ThenView_with_anything_but_an_anonymous_object_must_match_whole()
    {
        Chores.Scenario("count").Given(Dishes).ThenView("Count", h => h.Count, 1);
        Should.Throw<GwtAssertionException>(() => Chores.Scenario("count").Given(Dishes).ThenView("Count", h => h.Count, 2));
        Chores.Scenario("board").Given(Dishes).ThenView("Chore Board", h => ChoreBoard.Project(h, Today),
            new ChoreBoard([new ChoreBoard.Row("c-1", "Dishes", Cadence.Daily, null)]));
        Chores.Scenario("nothing").ThenView<object?>("Nothing", _ => null, null);
    }

    [Fact]
    public void ThenView_refuses_a_When() =>
        Should.Throw<InvalidOperationException>(() =>
            Chores.Scenario("x").Given(Dishes).When("Record", _ => Decision.Nothing).ThenView("Count", h => h.Count, 1));

    [Fact]
    public void Given_flattens_lists() =>
        Chores.Scenario("flattened")
            .Given(new object[] { Dishes, new ChoreClaimed("c-1", "Nova", Today) }, new ChoreReleased("c-1", "Nova", Today))
            .ThenView("Count", h => h.Count, 3);
}
