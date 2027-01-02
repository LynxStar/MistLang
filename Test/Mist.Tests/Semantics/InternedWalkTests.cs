using Mist.ProgramModel.Construction.Resolution;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class InternedWalkTests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("--", "")]
    [InlineData("+-+", "0,2")]
    [InlineData("-++-", "1,2")]
    public void OnlyVisiblePositionsAreReturnedAndTheEndIsFinal(string entries, string expected)
    {
        var walk = new InternedWalk(entries.Length, index => entries[index] == '+');
        var reached = new List<int>();
        while(walk.Next() is { } index)
        {
            reached.Add(index);
        }

        Assert.Equal(expected, string.Join(",", reached));
        Assert.Null(walk.Next());
        Assert.Equal(reached.Count, InternedWalk.CountOf(entries.Length, index => entries[index] == '+'));
    }

    [Fact]
    public void EachPositionIsAskedOnceAndOnlyWhenTheWalkReachesIt()
    {
        var asked = new List<int>();
        var walk = new InternedWalk(3, index =>
        {
            asked.Add(index);
            return true;
        });

        Assert.Empty(asked);
        Assert.Equal(0, walk.Next());
        Assert.Equal([0], asked);
        Assert.Equal(1, walk.Next());
        Assert.Equal(2, walk.Next());
        Assert.Null(walk.Next());
        Assert.Null(walk.Next());
        Assert.Equal([0, 1, 2], asked);
    }

    [Fact]
    public void ASequenceReadsItsLengthAndEachConditionAsTheWalkMoves()
    {
        var visible = false;
        var sequence = new InternedSequence<int> { 1, { 2, _ => visible }, { 3, _ => !visible } };
        using var walk = sequence.GetEnumerator();
        sequence.Add(4);

        Assert.Equal([1, 3, 4], sequence);
        Assert.Equal(3, sequence.Count);
        Assert.True(walk.MoveNext());
        visible = true;
        sequence.Add(5);
        Assert.True(walk.MoveNext());
        Assert.Equal(2, walk.Current);
        Assert.True(walk.MoveNext());
        Assert.Equal(4, walk.Current);
        Assert.False(walk.MoveNext());
    }
}