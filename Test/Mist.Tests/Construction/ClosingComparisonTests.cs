using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class ClosingComparisonTests
{
    [Fact]
    public void AConstructedAliasAndRefinementInsideAPackUseTheUnderlyingCopy()
    {
        var item = Class("Item");
        var domain = Class("Type");
        var alias = new TypeAlias("Same<>", "Probe", null, null, new TypeAliasDeclarationNode());
        alias.AliasedType = DeclarationFragments.Parameter(alias, alias.Scope, "T");
        var written = new ConstructedType(alias, [Refined(item, "Checked")]);
        var plain = new LiftedType(domain, new TypePackValue([item]));
        var packed = new LiftedType(domain, new TypePackValue([written]));

        Assert.True(ClosingComparison.Copy.Equals(plain, packed));
        Assert.Equal(ClosingComparison.Copy.GetHashCode(plain), ClosingComparison.Copy.GetHashCode(packed));
        Assert.False(ClosingComparison.Exact.Equals(plain, packed));
    }

    [Fact]
    public void ErasingARefinementPreservesOwnershipAndNominalTypes()
    {
        var item = Class("Item");
        var borrowed = new QualifiedType(item, OwnershipKind.Borrowed);
        var refined = Refined(borrowed);

        Assert.True(ClosingComparison.Copy.Equals(borrowed, refined));
        Assert.False(ClosingComparison.Copy.Equals(item, refined));
        Assert.False(ClosingComparison.Copy.Equals(item, Newtype("Wrapped", item)));
    }

    [Fact]
    public void ASignatureKeepsItsOwnRefinementsButSharesItsGenericCopies()
    {
        var item = Class("Item");
        var refined = Refined(item, "Checked");
        var box = Class("Box<>");
        var plain = new FunctionType([item], new ConstructedType(box, [item]));
        var same = new FunctionType([item], new ConstructedType(box, [refined]));
        var different = new FunctionType([refined], plain.ReturnType);

        Assert.True(ClosingComparison.Storage.Equals(plain, same));
        Assert.Equal(ClosingComparison.Storage.GetHashCode(plain), ClosingComparison.Storage.GetHashCode(same));
        Assert.False(ClosingComparison.Storage.Equals(plain, different));
        Assert.False(ClosingComparison.Exact.Equals(plain, same));
        Assert.True(ClosingComparison.Copy.Equals(plain, different));
    }
}