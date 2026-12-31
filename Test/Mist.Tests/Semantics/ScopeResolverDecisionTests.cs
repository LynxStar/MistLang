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
        var tuple = ParsedSyntax.Parse($"(Int32 {name}, String other)", MistParser.WithPositions.ParseSingleTypeRef);
        var resolution = f.Builder.Resolver.ResolveWithFailure(tuple, f.Scope);

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.False(resolution.IsFailed);
        var named = Assert.IsType<NamedTupleType>(resolution.Type);
        Assert.Equal(new string?[] { name, "other" }, named.ElementNames);
        Assert.Same(
            f.Built.Interner.GetOrCreateTupleType([f.Built.Type("Int32"), f.Built.Type("String")]),
            named.Underlying);
    }
}