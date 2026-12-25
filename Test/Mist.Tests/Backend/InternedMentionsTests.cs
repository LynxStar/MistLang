using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class InternedMentionsTests
{
    private readonly TypeInterner interner = new();
    private readonly ClassType box = HandBuiltModel.Class("Box");
    private readonly TypeParameter first = new("T", 0, new Scope(null), null);
    private readonly TypeParameter second = new("U", 1, new Scope(null), null);

    [Fact]
    public void ATypeInternedAfterAQuery_IsFoundByTheNext()
    {
        var mentions = Index();
        var early = interner.GetOrCreateConstructedType(box, [first]);
        Assert.Equal([early], mentions.Of([first]));

        var late = interner.GetOrCreateConstructedType(box, [early]);

        Assert.Equal([early, late], mentions.Of([first]));
    }

    [Fact]
    public void AnAnswer_IsUnchangedByInterningWhileItIsRead()
    {
        var mentions = Index();
        var early = interner.GetOrCreateConstructedType(box, [first]);
        var answer = mentions.Of([first]);

        _ = interner.GetOrCreateConstructedType(box, [early]);

        Assert.Equal([early], answer);
    }

    [Fact]
    public void TypesAreListedOnceInInterningOrder_WhateverOrderTheParametersComeIn()
    {
        var ofSecond = interner.GetOrCreateConstructedType(box, [second]);
        var ofBoth = interner.GetOrCreateConstructedType(box, [first, second]);
        var closed = interner.GetOrCreateConstructedType(box, [HandBuiltModel.Class("Leaf")]);
        var ofFirst = interner.GetOrCreateConstructedType(box, [first]);

        Assert.Equal([ofSecond, ofBoth, ofFirst], Index().Of([first, second]));
        Assert.Equal([ofBoth, closed, ofFirst], Index(type => ReferenceEquals(type, closed)).Of([first]));
    }

    [Fact]
    public void AnElementOfAPack_IsFoundByItsPack()
    {
        var pack = new TypeParameter("Ts", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };
        var element = interner.GetOrCreateConstructedType(box, [pack.ElementAt(0)]);

        Assert.Equal([element], Index().Of([pack]));
    }

    private InternedMentions<ConstructedType> Index(Func<ConstructedType, bool>? alwaysIncluded = null)
    {
        return new InternedMentions<ConstructedType>(interner.ConstructedTypes, new CarriedParameters().Of, alwaysIncluded ?? (_ => false));
    }
}