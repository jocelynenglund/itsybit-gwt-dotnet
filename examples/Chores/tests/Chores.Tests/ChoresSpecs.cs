namespace Chores.Tests;

public class ChoresSpecs
{
    private static readonly HistoryChapter Chores = new("Chores");
    private static readonly ChoreCreated Dishes = new("c-1", "Dishes");

    [Fact]
    public void Free() => Chores.Scenario("Anybody can take a free chore")
        .Given(Dishes)
        .When("Claim Chore", new ClaimChore("c-1", "Nova"), ClaimChoreSlice.Decide)
        .Then(new ChoreClaimed("c-1", "Nova"));

    [Fact]
    public void Missing() => Chores.Scenario("A chore that isn't there can't be taken")
        .Given()
        .When("Claim Chore", new ClaimChore("c-9", "Nova"), ClaimChoreSlice.Decide)
        .ThenNothing("No such chore", "NotFound");

    [Fact]
    public void Taken() => Chores.Scenario("A taken chore stays taken")
        .Given(Dishes, new ChoreClaimed("c-1", "Nova"))
        .When("Claim Chore", new ClaimChore("c-1", "Nils"), ClaimChoreSlice.Decide)
        .ThenNothing("Someone else has taken that one", "Conflict");
}
