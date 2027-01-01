using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class TypePairTests
{
    [Fact]
    public void ASignaturePairsEachInputAndTheResultInTheCallersDirection()
    {
        var first = HandBuiltModel.Class("First");
        var second = HandBuiltModel.Class("Second");
        var result = HandBuiltModel.Class("Result");
        var left = new FunctionType([first, second], result);
        var right = new FunctionType([second, result], first);

        Assert.True(TypePairs.Signature(left, right, (a, b) =>
            (a == first && b == second) || (a == second && b == result) || (a == result && b == first)));
    }

    [Fact]
    public void ASharedPrefixCannotMakeASecondArgumentDisappear()
    {
        var definition = HandBuiltModel.Class("Container");
        var item = HandBuiltModel.Class("Item");
        var left = new ConstructedType(definition, [item]);
        var right = new ConstructedType(definition, [item, item]);

        Assert.False(TypePairs.Construction(left, right, ReferenceEquals));
    }

    [Fact]
    public void UnionFormationKeepsTheDelegateThatMistSignatureIdentityIgnores()
    {
        var item = HandBuiltModel.Class("Item");
        var first = new FunctionType([item], item, clrDelegateType: HandBuiltModel.Class("First"));
        var second = new FunctionType([item], item, clrDelegateType: HandBuiltModel.Class("Second"));

        Assert.True(TypeIdentity.Same(first, second));
        Assert.False(TypeIdentity.DiffersAtMostInTupleNames(first, second));
    }

    [Fact]
    public void AFunctionInsideAnAnonymousMemberComparesItsUnionsByPosition()
    {
        var first = HandBuiltModel.Class("First");
        var second = HandBuiltModel.Class("Second");
        var left = new AnonymousType(["F"], [new FunctionType([new UnionType([first, second])], first)]);
        var matching = new AnonymousType(["F"], [new FunctionType([new UnionType([first, second])], first)]);
        var reversed = new AnonymousType(["F"], [new FunctionType([new UnionType([second, first])], first)]);

        Assert.True(ConversionRelation.IsIdentity(left, matching));
        Assert.False(ConversionRelation.IsIdentity(left, reversed));
    }
}