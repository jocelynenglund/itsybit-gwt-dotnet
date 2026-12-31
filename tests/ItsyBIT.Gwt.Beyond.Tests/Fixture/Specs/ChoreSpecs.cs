using Fixture.App;
using ItsyBIT.Gwt;
using Xunit;

namespace Fixture.Specs;

public class ChoreSpecs
{
    private static readonly HistoryChapter Chores = new("Chores");
    private static readonly HistoryChapter Kids = new("Kids");
    private static readonly ChoreAdded Dishes = new("dishes", 2, null);

    [Fact]
    public void Adding() =>
        Chores.Scenario("Dishes at two stars")
            .When("Add Chore", new AddChore("dishes", 2), (h, c) => AddChoreSlice.Decide(h, c))
            .Then(new ChoreAdded("dishes", 2, null));

    // two scenarios in one test method: only the planned one counts
    [Fact]
    public void Refusing()
    {
        Chores.Scenario("A chore needs a name")
            .When("Add Chore", new AddChore(" ", 1), (h, c) => AddChoreSlice.Decide(h, c))
            .ThenNothing("a chore needs a name");
        Chores.Scenario("Already there")
            .Given(Dishes)
            .When("Add Chore", new AddChore("dishes", 9, "soap"), (h, c) => AddChoreSlice.Decide(h, c))
            .ThenNothing("already there");
    }

    // the app's own test reaches the cap at five stars; a plan without it must still list it
    [Fact]
    public void Capped() =>
        Chores.Scenario("Nine stars are five")
            .When("Add Chore", new AddChore("bins", 9, "green"), (h, c) => AddChoreSlice.Decide(h, c))
            .Then(new ChoreAdded("bins", 5, "green"));

    [Theory]
    [InlineData("Done for one star", 1, 1)]
    [InlineData("Done for two stars", 2, 2)]
    public void Done(string title, int stars, int bonus) =>
        Chores.Scenario(title)
            .Given(new ChoreAdded("dishes", stars, null))
            .When("Done", h => DoneSlice.Decide(h, "dishes", "Elsa"))
            .Then(new ChoreDone("dishes", "Elsa"), new StarsAwarded("Elsa", bonus));

    private static Task<bool> Later() => Task.FromResult(true);

    [Fact]
    public async Task The_list()
    {
        await Task.Yield();
        await Later();
        Chores.Scenario("The list shows the chores")
            .Given(Dishes)
            .ThenView("choreList", ChoreList.Project, new[] { new Row("dishes", 2, "dishes") });
    }

    [Fact]
    public void Kid_stars() =>
        Kids.Scenario("Stars add up")
            .Given(new ChoreDone("dishes", "Elsa"), new StarsAwarded("Elsa", 2))
            .ThenView("kidStars", KidStars.Project, 2);

    // the same title in two chapters
    [Fact]
    public void Kid_needs_a_name() =>
        Kids.Scenario("A chore needs a name")
            .Given(Dishes)
            .When("Done", h => DoneSlice.Decide(h, "windows", "Elsa"))
            .ThenNothing("no such chore");

    private static Scenario<IReadOnlyList<object>, ItsyBIT.Decisions.Decision> Morning(string title) =>
        Chores.Scenario(title).Given(Dishes, new ChoreDone("dishes", "Elsa"));

    // built by a helper
    [Fact]
    public void Comes_back() =>
        Morning("A done chore comes back")
            .When("Again", h => Again.Decide(h, new DateOnly(2030, 1, 7)))
            .Then(new ChoreAdded("dishes", 1, null));

    [Fact]
    public void Not_built() =>
        Chores.Scenario("Renaming a chore")
            .When("Rename", h => StubSlice.Decide(h, "dishes"))
            .Then(new ChoreRemoved("dishes"));

    [Fact]
    public void Wrong() =>
        Chores.Scenario("Wrong on purpose")
            .Given(Dishes)
            .When("Done", h => DoneSlice.Decide(h, "dishes", "Bo"))
            .ThenNothing("this does not happen");

    [Fact]
    public void Removing() =>
        Chores.Scenario("Removing a chore")
            .Given(Dishes)
            .When("Remove", h => RemoveSlice.Decide(h, "dishes"))
            .Then(new ChoreRemoved("dishes"));

    // not a scenario: it must not count
    [Fact]
    public void Plain() => Assert.NotNull(DoneSlice.Decide([], "x", "y").Error);
}
