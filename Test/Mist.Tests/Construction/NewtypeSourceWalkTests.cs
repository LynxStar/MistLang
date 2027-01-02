using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class NewtypeSourceWalkTests
{
    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData("A", "ABC")]
    [InlineData("B", "BCA")]
    [InlineData("T", "BCA")]
    [InlineData("TAC", "BCA")]
    [InlineData("SA", "SABC")]
    [InlineData("NEV", "")]
    public void ACycleIsListedOnceFromTheNewtypeTheWalkEntersItAt(string starts, string expected)
    {
        var loop = HandBuiltModel.Newtype("A", ErrorType.Instance);
        var last = Over("C<>", loop, built.Type("Int32"));
        var middle = Over("B<>", last, built.Type("String"));
        loop.SourceType = new ConstructedType(middle, [built.Type("Int32")]);
        var self = HandBuiltModel.Newtype("S", ErrorType.Instance);
        self.SourceType = self;
        var end = HandBuiltModel.Newtype("E", HandBuiltModel.Struct("Root"));
        end.SourceType = new ConstructedType(HandBuiltModel.Struct("Root<>"), [loop]);
        var absent = HandBuiltModel.Newtype("V", ErrorType.Instance);
        absent.SourceType = null;
        var named = new Dictionary<char, Newtype>
        {
            ['A'] = loop,
            ['B'] = middle,
            ['C'] = last,
            ['T'] = HandBuiltModel.Newtype("T", middle),
            ['S'] = self,
            ['N'] = HandBuiltModel.Newtype("N", end),
            ['E'] = end,
            ['V'] = absent,
        };

        var found = NewtypeSourceCycles.Find(starts.Select(start => named[start]));

        Assert.Equal(expected.Select(name => (IMistType)named[name]), found, ReferenceEqualityComparer.Instance);
    }

    private static Newtype Over(string name, Newtype definition, IMistType argument)
    {
        return HandBuiltModel.Newtype(name, new ConstructedType(definition, [argument]));
    }
}