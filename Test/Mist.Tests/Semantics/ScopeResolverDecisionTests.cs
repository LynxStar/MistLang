using Mist.Generated;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ScopeResolverDecisionTests
{
    private readonly BindingFragments f = new();

    [Theory]
    [InlineData("Item0")]
    [InlineData("Item01")]
    public void ATupleElementNameWithALeadingZeroIndexIsNoPositionalAccessorAndIsKept(string name)
    {
        var first = BindingFragments.At<TupleTypeElementNode>(10);
        first.Type = BindingFragments.TypeName("Int32");
        first.Name = BindingFragments.Token(name);
        var second = BindingFragments.At<TupleTypeElementNode>(17);
        second.Type = BindingFragments.TypeName("String");
        second.Name = BindingFragments.Token("other");

        var resolution = f.Builder.Resolver.ResolveWithFailure(
            new TupleSingleTypeRefSingleTypeRefNode { First = first, Rest = second, TupleTypeElements = [] }, f.Scope);

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.False(resolution.IsFailed);
        var named = Assert.IsType<NamedTupleType>(resolution.Type);
        Assert.Equal(new string?[] { name, "other" }, named.ElementNames);
        Assert.Same(
            f.Built.Interner.GetOrCreateTupleType([f.Built.Type("Int32"), f.Built.Type("String")]),
            named.Underlying);
    }
}