using System.Reflection;
using Mist.ProgramModel.Construction.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class NewtypeTargetTests
{
    [Fact]
    public void TheSelectedAssemblyDecidesAndTheCompilerHoldsNoTwinBesideIt()
    {
        var target = typeof(NewtypeTargetTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var source = HandBuiltModel.Struct("Source");
        var clone = HandBuiltModel.Struct("Renamed");
        var plan = NewtypeConversionRules.Plan(clone, source, new NewtypeEntities(source, new HandBuiltModel().Interner));
        Assert.Equal(NewtypeConversionKind.Copied, plan.Kind);

        Type[] decisions = [typeof(NewtypeSourceCycles), typeof(NewtypeConversionRules), typeof(INewtypeEntities), plan.GetType()];
        Assert.All(decisions, type => Assert.Equal(target, type.Assembly.GetName().Name));
        Assert.All(decisions, type => Assert.Equal(target == "Mist.Core", typeof(NewtypeConversions).Assembly.GetType(type.FullName!) is not null));
    }
}