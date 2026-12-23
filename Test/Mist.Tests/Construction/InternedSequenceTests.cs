using Mist.ProgramModel.Construction.Resolution;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class InternedSequenceTests
{
    [Fact]
    public void AWalkThatInternsMore_EndsWhereItBegan()
    {
        var sequence = new InternedSequence<int> { 1, 2 };
        var walked = new List<int>();

        foreach(var item in sequence)
        {
            walked.Add(item);
            sequence.Add(item + 2);
        }

        Assert.Equal([1, 2], walked);
        Assert.Equal([1, 2, 3, 4], sequence);
    }
}