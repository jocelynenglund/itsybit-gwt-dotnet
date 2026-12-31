using System.Text.Json;
using System.Text.Json.Nodes;
using static ItsyBIT.Gwt.Gwt;

namespace ItsyBIT.Gwt.Tests;

/// <summary>
/// Pending comes from the stub: a slice that throws NotBuiltYetException is pending (one line to
/// Console, the run doesn't fail) unless GWT_RUN_PENDING asks for it red. Every pending scenario is
/// exported with pending / passing:false / pendingReason and the planned outcome as `then`. Real
/// slices, and any other exception, are ordinary.
/// </summary>
[Collection("console")]
public class PendingTests
{
    private static readonly HistoryChapter Chores = new("Chores");
    private static readonly DateOnly Today = new(2026, 10, 24);
    private static readonly ChoreCreated Dishes = new("c-1", "Dishes", Cadence.Weekly);

    // The slices are not built yet: stubs that throw (in the spec class, so the export has no slice for them).
    private static Decision ReleaseChore(IReadOnlyList<object> history, ClaimChore cmd) =>
        throw new NotBuiltYetException();
    private static ChoreBoard ChoreReport(IReadOnlyList<object> history) =>
        throw new NotBuiltYetException();

    private static string Compact(JsonNode? node) => node!.ToJsonString(new JsonSerializerOptions { WriteIndented = false });

    private static string CaptureConsole(Action act)
    {
        var saved = Console.Out;
        var sw = new StringWriter();
        Console.SetOut(sw);
        try { act(); } finally { Console.SetOut(saved); }
        return sw.ToString();
    }

    private static JsonObject Exported(string title) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(TestExport.Directory, "PendingTests.test.json")))!.AsArray()
            .Select(s => s!.AsObject()).Single(s => (string)s["title"]! == title);

    private static void Events_from_a_stub() =>
        Chores.Scenario("Events from a stub")
            .Given(Dishes)
            .When("Release Chore", new ClaimChore("c-1", "Nova"), ReleaseChore)
            .Then(Event<ChoreReleased>(new { choreId = "c-1", by = ANY, on = Where(e => e.ValueKind == JsonValueKind.String) }));

    private static void Refusal_from_a_stub() =>
        Chores.Scenario("A refusal from a stub")
            .Given(Dishes)
            .When("Release Chore", new ClaimChore("c-1", "Nils"), ReleaseChore)
            .ThenNothing("Not yours to release");

    private static void Nothing_from_a_stub() =>
        Chores.Scenario("Nothing from a stub")
            .Given(Dishes)
            .When("Release Chore", new ClaimChore("c-1", "Nils"), ReleaseChore)
            .ThenNothing();

    private static void View_from_a_stub() =>
        Chores.Scenario("A view from a stub")
            .Given(Dishes)
            .ThenView("Chore Report", ChoreReport, new { total = ANY, chores = new[] { new { choreId = "c-1" } } });

    private static void Real_and_passing() =>
        Chores.Scenario("A real slice that passes")
            .Given(Dishes)
            .When("Claim Chore", new ClaimChore("c-1", "Nova"), (h, c) => ClaimChoreSlice.Decide(h, c, Today))
            .Then(Event<ChoreClaimed>(new { choreId = "c-1", by = "Nova" }));

    private static void Real_and_failing() =>
        Chores.Scenario("A real slice that fails")
            .Given(Dishes)
            .When("Claim Chore", new ClaimChore("c-1", "Nova"), (h, c) => ClaimChoreSlice.Decide(h, c, Today))
            .Then(Event<ChoreClaimed>(new { by = "Nils" }));

    [Fact]
    public void A_stub_that_throws_NotBuiltYet_is_pending_not_failed_and_says_so_on_the_console()
    {
        var output = CaptureConsole(() =>
        {
            Events_from_a_stub();
            Refusal_from_a_stub();
            Nothing_from_a_stub();
            View_from_a_stub();
        });

        output.ShouldContain("pending: Chores › Events from a stub: not built yet");
        output.ShouldContain("pending: Chores › A refusal from a stub: not built yet");
        output.ShouldContain("pending: Chores › Nothing from a stub: not built yet");
        output.ShouldContain("pending: Chores › A view from a stub: not built yet");
    }

    [Fact]
    public void NotBuiltYetException_says_not_built_yet_and_is_a_NotImplementedException()
    {
        var e = new NotBuiltYetException();
        e.Message.ShouldBe("not built yet");
        e.ShouldBeAssignableTo<NotImplementedException>();
    }

    [Fact]
    public void A_real_slice_passes_quietly()
    {
        CaptureConsole(Real_and_passing).ShouldBe("");
    }

    [Fact]
    public void A_real_slice_with_a_wrong_result_is_an_ordinary_failure_not_pending()
    {
        var output = CaptureConsole(() => Should.Throw<GwtAssertionException>(Real_and_failing));
        output.ShouldBe("");
    }

    [Fact]
    public void Other_exceptions_are_ordinary_failures_not_pending()
    {
        var output = CaptureConsole(() =>
        {
            Should.Throw<InvalidOperationException>(() => Chores.Scenario("Throws something else")
                .Given(Dishes)
                .When("Release Chore", new ClaimChore("c-1", "Nova"), (Func<IReadOnlyList<object>, ClaimChore, Decision>)((h, c) => throw new InvalidOperationException("boom")))
                .Then(Event<ChoreReleased>(new { choreId = "c-1" })));
            var plain = Should.Throw<NotImplementedException>(() => Chores.Scenario("Plain NotImplemented")
                .Given(Dishes)
                .When("Release Chore", new ClaimChore("c-1", "Nova"), (Func<IReadOnlyList<object>, ClaimChore, Decision>)((h, c) => throw new NotImplementedException("Release Chore")))
                .Then(Event<ChoreReleased>(new { choreId = "c-1" })));
            plain.ShouldNotBeOfType<NotBuiltYetException>();
            Should.Throw<InvalidOperationException>(() => Chores.Scenario("A view that throws something else")
                .Given(Dishes)
                .ThenView<ChoreBoard>("Chore Report", h => throw new InvalidOperationException("boom"), new { }));
        });
        output.ShouldBe("");
    }

    [Fact]
    public void With_GWT_RUN_PENDING_a_stub_is_red()
    {
        using (Gwt.RunPendingForThisTest(true))
        {
            Should.Throw<NotBuiltYetException>(Events_from_a_stub);
            Should.Throw<NotBuiltYetException>(Refusal_from_a_stub);
            Should.Throw<NotBuiltYetException>(Nothing_from_a_stub);
            Should.Throw<NotBuiltYetException>(View_from_a_stub);
            Real_and_passing();   // a real slice is unaffected
            Should.Throw<GwtAssertionException>(Real_and_failing);
        }
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("true", true)]
    [InlineData("0", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void GWT_RUN_PENDING_is_any_value_but_empty_or_zero(string? value, bool expected) =>
        Gwt.IsRunPending(value).ShouldBe(expected);

    [Fact]
    public void Misuse_is_still_misuse_with_a_stub()
    {
        Should.Throw<ArgumentException>(() => Chores.Scenario("Then with no events").Given(Dishes)
            .When("Release Chore", new ClaimChore("c-1", "Nova"), ReleaseChore).Then());
        Should.Throw<InvalidOperationException>(() => Chores.Scenario("View after a When")
            .When("Release Chore", new ClaimChore("c-1", "Nova"), ReleaseChore)
            .ThenView("Chore Board", h => ChoreBoard.Project(h, Today), new { }));
        Should.Throw<InvalidOperationException>(() => Chores.Scenario("Then with no When").Given(Dishes)
            .Then(Event<ChoreClaimed>(new { by = "Nova" })));
        Should.Throw<InvalidOperationException>(() => Chores.Scenario("Nothing with no When").ThenNothing());
    }

    [Fact]
    public void Pending_scenarios_are_exported_with_the_planned_outcome_and_live_ones_gain_no_fields()
    {
        CaptureConsole(() =>
        {
            Events_from_a_stub();
            Refusal_from_a_stub();
            Nothing_from_a_stub();
            View_from_a_stub();
            Real_and_passing();
        });

        var events = Exported("Events from a stub");
        string.Join(",", events.Select(kv => kv.Key)).ShouldBe("chapter,title,given,when,whenData,then,spec,pending,passing,pendingReason");
        events["pending"]!.GetValue<bool>().ShouldBeTrue();
        events["passing"]!.GetValue<bool>().ShouldBeFalse();
        events["pendingReason"]!.GetValue<string>().ShouldBe("not built yet");
        Compact(events["then"]).ShouldBe("""{"events":[{"type":"ChoreReleased","data":{"choreId":"c-1","by":"ANY","on":"(predicate)"}}]}""");
        Compact(events["whenData"]).ShouldBe("""{"choreId":"c-1","by":"Nova"}""");

        var refusal = Exported("A refusal from a stub");
        Compact(refusal["then"]).ShouldBe("""{"rejected":"Not yours to release"}""");
        refusal["passing"]!.GetValue<bool>().ShouldBeFalse();
        refusal["pendingReason"]!.GetValue<string>().ShouldBe("not built yet");

        var nothing = Exported("Nothing from a stub");
        Compact(nothing["then"]).ShouldBe("""{"nothing":true}""");

        var view = Exported("A view from a stub");
        Compact(view["then"]).ShouldBe("""{"view":"Chore Report","value":{"total":"ANY","chores":[{"choreId":"c-1"}]}}""");
        view["when"].ShouldBeNull();
        view["passing"]!.GetValue<bool>().ShouldBeFalse();

        // a live scenario gains no fields
        string.Join(",", Exported("A real slice that passes").Select(kv => kv.Key))
            .ShouldBe("chapter,title,given,when,whenData,then,spec,slice");
    }

    private static Func<IReadOnlyList<object>, ClaimChore, Decision> Throwing(Exception e) => (h, c) => throw e;

    private static string Wrapped(Exception e, string title)
    {
        var output = CaptureConsole(() => Chores.Scenario(title).Given(Dishes)
            .When("Release Chore", new ClaimChore("c-1", "Nova"), Throwing(e))
            .Then(Event<ChoreReleased>(new { choreId = "c-1" })));
        return output;
    }

    [Fact]
    public void A_NotBuiltYet_wrapped_one_level_is_still_pending()
    {
        Wrapped(new System.Reflection.TargetInvocationException(new NotBuiltYetException()), "Reflection")
            .ShouldContain("pending: Chores › Reflection: not built yet");
        Wrapped(new AggregateException(new NotBuiltYetException(), new NotBuiltYetException()), "Aggregate")
            .ShouldContain("pending: Chores › Aggregate: not built yet");
        Wrapped(new AggregateException(new AggregateException(new NotBuiltYetException())), "Nested aggregate")
            .ShouldContain("pending: Chores › Nested aggregate: not built yet");
    }

    [Fact]
    public void A_wrapped_exception_that_is_not_all_NotBuiltYet_is_an_ordinary_failure()
    {
        Should.Throw<System.Reflection.TargetInvocationException>(() =>
            Wrapped(new System.Reflection.TargetInvocationException(new InvalidOperationException("boom")), "Other inner"));
        Should.Throw<AggregateException>(() =>
            Wrapped(new AggregateException(new NotBuiltYetException(), new InvalidOperationException("boom")), "Mixed"));
        Should.Throw<AggregateException>(() =>
            Wrapped(new AggregateException(new InvalidOperationException("boom")), "Aggregate of other"));
    }

    [Fact]
    public void With_GWT_RUN_PENDING_a_wrapped_NotBuiltYet_is_red()
    {
        using (Gwt.RunPendingForThisTest(true))
            Should.Throw<System.Reflection.TargetInvocationException>(() =>
                Wrapped(new System.Reflection.TargetInvocationException(new NotBuiltYetException()), "Red"));
    }

    [Fact]
    public void Run_red_or_not_the_export_is_the_same()
    {
        using (Gwt.RunPendingForThisTest(true))
            Should.Throw<NotBuiltYetException>(Events_from_a_stub);
        var red = Compact(Exported("Events from a stub"));
        CaptureConsole(Events_from_a_stub);
        Compact(Exported("Events from a stub")).ShouldBe(red);
    }
}

[CollectionDefinition("console", DisableParallelization = true)]
public class ConsoleCollection;
