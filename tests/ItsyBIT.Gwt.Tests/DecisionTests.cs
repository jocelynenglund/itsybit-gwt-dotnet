namespace ItsyBIT.Gwt.Tests;

/// <summary>ItsyBIT.Decisions: what a Decide returns.</summary>
public class DecisionTests
{
    [Fact]
    public void Accept_carries_events_and_is_accepted()
    {
        var d = Decision.Accept(new ChoreCreated("c-1", "Dishes", Cadence.Daily));
        d.Accepted.ShouldBeTrue();
        d.Events.Count.ShouldBe(1);
        d.Kind.ShouldBe(ErrorKind.None);
        Decision.Accept(new List<object> { 1, 2 }).Events.Count.ShouldBe(2);
    }

    [Fact]
    public void Nothing_is_accepted_with_no_events()
    {
        Decision.Nothing.Accepted.ShouldBeTrue();
        Decision.Nothing.Events.ShouldBeEmpty();
        Decision.Accept().Events.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(ErrorKind.Invalid, 400)]
    [InlineData(ErrorKind.Forbidden, 403)]
    [InlineData(ErrorKind.NotFound, 404)]
    [InlineData(ErrorKind.Conflict, 409)]
    [InlineData(ErrorKind.None, 200)]
    public void Each_kind_maps_to_one_status(ErrorKind kind, int status) => kind.StatusCode().ShouldBe(status);

    [Fact]
    public void Refusals_carry_their_error_and_kind()
    {
        Decision.Reject("No").ShouldBe(new Decision([], "No", ErrorKind.Invalid), new DecisionComparer());
        Decision.Conflict("Taken").Kind.ShouldBe(ErrorKind.Conflict);
        Decision.NotFound("Gone").Kind.ShouldBe(ErrorKind.NotFound);
        Decision.Forbidden("Not yours").Kind.ShouldBe(ErrorKind.Forbidden);
        Decision.Invalid("Bad").Accepted.ShouldBeFalse();
        Should.Throw<ArgumentException>(() => Decision.Reject("No", ErrorKind.None));
    }

    private sealed class DecisionComparer : IEqualityComparer<Decision>
    {
        public bool Equals(Decision? a, Decision? b) => a!.Error == b!.Error && a.Kind == b.Kind && a.Events.SequenceEqual(b.Events);
        public int GetHashCode(Decision d) => 0;
    }
}
