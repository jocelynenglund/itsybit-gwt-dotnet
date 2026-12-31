using System.Text.Json;
using System.Text.Json.Nodes;
using static ItsyBIT.Gwt.Gwt;

namespace ItsyBIT.Gwt.Tests;

/// <summary>
/// GWT_EXPORT writes &lt;dir&gt;/&lt;TestFile&gt;.test.json in itsybit-gwt's shape:
/// <c>[{ chapter, title, given: [{type, data}], when, whenData?, then: {events}|{rejected}|{nothing}|{view, value} }]</c>.
/// The whole check is one Fact, because the export file is per source file and shared.
/// </summary>
public class ExportTests
{
    private static readonly HistoryChapter Chores = new("Chores");
    private static readonly DateOnly Today = new(2026, 10, 24);
    private static readonly ChoreCreated Dishes = new("c-1", "Dishes", Cadence.Weekly);

    [Fact]
    public void Each_passing_scenario_is_exported_in_gwt_mjs_shape()
    {
        var dir = TestExport.Directory;

        Chores.Scenario("Anybody can take a free chore")
            .Given(Dishes)
            .When("Claim Chore", new ClaimChore("c-1", "Nova"), (h, c) => ClaimChoreSlice.Decide(h, c, Today))
            .Then(new ChoreClaimed("c-1", "Nova", Today));
        // Run twice from one line (as a Theory's rows are): exported once.
        for (var row = 0; row < 2; row++)
            Chores.Scenario("A taken chore can't be taken")
                .Given(Dishes, new ChoreClaimed("c-1", "Nova", Today))
                .When("Claim Chore", h => ClaimChoreSlice.Decide(h, new ClaimChore("c-1", "Nils"), Today))
                .ThenNothing(Errors.Taken);
        Chores.Scenario("Taking your own chore again changes nothing")
            .Given(Dishes, new ChoreClaimed("c-1", "Nova", Today))
            .When("Claim Chore", new ClaimChore("c-1", "Nova"), (h, c) => ClaimChoreSlice.Decide(h, c, Today))
            .ThenNothing();
        Chores.Scenario("The board lists chores")
            .Given(Dishes)
            .ThenView("Chore Board", h => ChoreBoard.Project(h, Today), new { chores = new[] { new { name = "Dishes" } } });
        // A failing scenario is not exported.
        Should.Throw<GwtAssertionException>(() => Chores.Scenario("Fails").Given(Dishes)
            .When("Claim Chore", h => ClaimChoreSlice.Decide(h, new ClaimChore("c-1", "Nova"), Today)).ThenNothing());

        var path = Path.Combine(dir, "ExportTests.test.json");
        var json = JsonNode.Parse(File.ReadAllText(path))!.AsArray();
        json.Select(s => (string)s!["title"]!).ShouldBe([
            "Anybody can take a free chore", "A taken chore can't be taken",
            "Taking your own chore again changes nothing", "The board lists chores",
        ]);

        // Every entry has gwt.mjs's keys, in its order; whenData only when given; then where it
        // comes from (spec, slice: see SourceTests).
        json.Select(s => string.Join(",", s!.AsObject().Select(kv => kv.Key))).ShouldBe([
            "chapter,title,given,when,whenData,then,spec,slice",
            "chapter,title,given,when,then,spec,slice",
            "chapter,title,given,when,whenData,then,spec,slice",
            "chapter,title,given,when,then,spec,slice",
        ]);

        var first = json[0]!.DeepClone().AsObject();
        first.Remove("spec");
        first.Remove("slice");
        Compact(first).ShouldBe("""
            {"chapter":"Chores","title":"Anybody can take a free chore","given":[{"type":"ChoreCreated","data":{"choreId":"c-1","name":"Dishes","cadence":"Weekly"}}],"when":"Claim Chore","whenData":{"choreId":"c-1","by":"Nova"},"then":{"events":[{"type":"ChoreClaimed","data":{"choreId":"c-1","by":"Nova","on":"2026-10-24"}}]}}
            """);
        Compact(json[1]!["then"]).ShouldBe("""{"rejected":"Someone else has taken that one today"}""");
        Compact(json[2]!["given"]).ShouldBe("""
            [{"type":"ChoreCreated","data":{"choreId":"c-1","name":"Dishes","cadence":"Weekly"}},{"type":"ChoreClaimed","data":{"choreId":"c-1","by":"Nova","on":"2026-10-24"}}]
            """);
        Compact(json[2]!["then"]).ShouldBe("""{"nothing":true}""");
        // A view: when is null, then is {view, value} with what the read model really showed.
        json[3]!["when"].ShouldBeNull();
        json[3]!.AsObject().ContainsKey("when").ShouldBeTrue();
        Compact(json[3]!["then"]).ShouldBe("""
            {"view":"Chore Board","value":{"chores":[{"choreId":"c-1","name":"Dishes","cadence":"Weekly","takenBy":null}]}}
            """);
    }

    [Fact]
    public void Directory_is_read_from_GWT_EXPORT()
    {
        // The variable is set for the whole run (TestExport), so only check the reading of it.
        GwtExport.Directory.ShouldBe(TestExport.Directory);
    }

    private static string Compact(JsonNode? node) => node!.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
}
