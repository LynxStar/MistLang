using System.Reflection;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding.Expressions;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class LiteralValueTargetTests
{
    [Fact]
    public void BothReadersUseOnlyTheSelectedDecoders()
    {
        var target = typeof(LiteralValueTargetTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var core = typeof(IntegerLiterals).Assembly;

        Assert.All([typeof(IntegerLiteralValues), typeof(CharacterLiteralValues)], decoder =>
        {
            Assert.Equal(target, decoder.Assembly.GetName().Name);
            if(decoder.Assembly != core)
            {
                Assert.Null(core.GetType(decoder.FullName!));
            }
        });
    }
}