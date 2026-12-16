using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class NewtypeSourceCycleTests
{
    [Fact]
    public void ReportsTheLoopWithoutItsIncomingChainOrAConcreteRoot()
    {
        var a = HandBuiltModel.Newtype("A", ErrorType.Instance);
        var b = HandBuiltModel.Newtype("B", a);
        a.SourceType = b;
        var enters = HandBuiltModel.Newtype("Enters", a);
        var root = HandBuiltModel.Struct("Root");
        var rooted = HandBuiltModel.Newtype("Valid", HandBuiltModel.Newtype("Other", root));
        var self = HandBuiltModel.Newtype("Self", ErrorType.Instance);
        self.SourceType = self;
        var generic = HandBuiltModel.Newtype("Generic<>", ErrorType.Instance);
        generic.SourceType = new ConstructedType(generic, [root]);

        Assert.Equal([a, b, self, generic], NewtypeSourceCycles.Find([enters, a, b, rooted, self, generic]));
    }
}