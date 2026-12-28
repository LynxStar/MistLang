using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class DistinctOverloadSignatureTests
{
    [Theory]
    [MemberData(nameof(OverloadDeclarations.Shapes), MemberType = typeof(OverloadDeclarations))]
    public void DistinctOrUnresolvedParametersDoNotRepeat(string shape)
    {
        var fragment = new DeclarationFragments();
        var (first, second) = new OverloadDeclarations(fragment).Pair(shape);

        Assert.False(OverloadSignature.Repeats(second, first));
        if(shape == "substitution")
        {
            var closing = TypeSubstitution.ForReceiver(new ConstructedType(first.DeclaringType!, [fragment.Built.Type("Int32")]));
            Assert.True(OverloadSignature.Repeats(second, first, closing));
        }
    }
}