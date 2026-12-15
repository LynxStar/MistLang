using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class SlotBorrowParameterBindingTests
{
    [Fact]
    public void BorrowedRefIsABorrowedRefParameterWrittenInItsOwnOrder()
    {
        var parameter = Build(refFirst: false, new SlotBorrowSpecifierParameterOwnershipSpecifierNode());

        Assert.Equal(new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Borrowed, ByRefDirection.Ref), parameter.Modifier);
        Assert.False(parameter.RefPrecedesOwnership);
    }

    [Fact]
    public void RefBorrowedIsTheSameParameterRecordedAsWrittenRefFirst()
    {
        var parameter = Build(refFirst: true, Written(new BorrowedSpecifierOwnershipSpecifierNode()));

        Assert.Equal(new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Borrowed, ByRefDirection.Ref), parameter.Modifier);
        Assert.True(parameter.RefPrecedesOwnership);
    }

    [Theory]
    [InlineData("borrowed", OwnershipKind.Borrowed)]
    [InlineData("frozen", OwnershipKind.Frozen)]
    [InlineData("owned", OwnershipKind.Owned)]
    public void ASpecifierWithoutRefLendsNoSlot(string specifier, OwnershipKind ownership)
    {
        var parameter = Build(refFirst: false, Written(Specifier(specifier)));

        Assert.Equal(new ParameterModifier(IsReadonly: false, IsRef: false, ownership, ByRefDirection.None), parameter.Modifier);
        Assert.False(parameter.RefPrecedesOwnership);
    }

    [Fact]
    public void ABareRefPrecedesNoOwnership()
    {
        var parameter = Build(refFirst: true, specifier: null);

        Assert.True(parameter.Modifier.IsRef);
        Assert.Equal(OwnershipKind.Unrestricted, parameter.Modifier.Ownership);
        Assert.False(parameter.RefPrecedesOwnership);
    }

    private static Parameter Build(bool refFirst, ParameterOwnershipSpecifierNode? specifier)
    {
        var f = new BindingFragments();
        f.Register(HandBuiltModel.Class("Node"));
        var node = BindingFragments.At<ParameterNode>(20);
        node.Name = BindingFragments.Token("n");
        node.Type = BindingFragments.TypeName("Node");
        node.RefModifier = refFirst ? BindingFragments.Token("ref") : null;
        node.OwnershipSpecifier = specifier;

        var parameter = Assert.Single(new ParameterBuilder(f.Builder.Resolver, f.Builder.Attributes, f.Diagnostics)
            .Resolve(new ParameterListNode { Parameter = node }, f.Types));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        return parameter;
    }

    private static WrittenOwnershipSpecifierParameterOwnershipSpecifierNode Written(OwnershipSpecifierNode specifier)
    {
        return new WrittenOwnershipSpecifierParameterOwnershipSpecifierNode { Specifier = specifier };
    }

    private static OwnershipSpecifierNode Specifier(string written)
    {
        return written switch
        {
            "borrowed" => new BorrowedSpecifierOwnershipSpecifierNode(),
            "frozen" => new FrozenSpecifierOwnershipSpecifierNode(),
            _ => new OwnedSpecifierOwnershipSpecifierNode(),
        };
    }
}