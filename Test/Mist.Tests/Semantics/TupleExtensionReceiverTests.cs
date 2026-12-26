using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class TupleExtensionReceiverTests
{
    private readonly ExtensionFragments f = new();
    private readonly TypeParameter a = Free("A", 0);
    private readonly TypeParameter b = Free("B", 1);

    [Fact]
    public void ATupleReceiverClosesTheBlocksParametersFromItsElements()
    {
        var method = f.Method(f.Block("", Tuple(a, b), "pair", a, b), "Kind", a, b);

        var found = Assert.Single(Found(new NamedTupleType(Tuple(f.Int, f.Text), ["left", null])));

        Assert.Same(method, found.SourceDeclaration);
        Assert.Equal([f.Int, f.Text], found.ParametersList.Select(parameter => parameter.Type));
    }

    [Fact]
    public void ATupleInsideAnotherReceiverClosesTheBlocksParameters()
    {
        _ = f.Method(f.Block("", f.Of(f.Box, Tuple(a, b)), "boxed", a, b), "Kind", a, b);

        var found = Assert.Single(Found(f.Of(f.Box, Tuple(f.Int, f.Text))));

        Assert.Equal([f.Int, f.Text], found.ParametersList.Select(parameter => parameter.Type));
    }

    [Theory]
    [InlineData("Int32", true)]
    [InlineData("String", false)]
    public void AnOptionalElementTeachesTheOptionalOnlyWhereItIsStoredApartFromItsValue(string element, bool isOptional)
    {
        var present = f.Binding.Built.Type(element);
        _ = f.Method(f.Block("", Tuple(Optional(a), f.Int), "optional", a), "Kind", a);

        var found = Assert.Single(Found(Tuple(Optional(present), f.Int)));

        Assert.Same(isOptional ? Optional(present) : present, Assert.Single(found.ParametersList).Type);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(TypeParameterConstraintKind.Struct, true)]
    [InlineData(TypeParameterConstraintKind.Class, false)]
    public void AnOptionalTypeParameterElementKeepsTheStorageOfItsClosings(TypeParameterConstraintKind? constraint, bool isOptional)
    {
        var present = Free("T", 0);
        if(constraint is { } kind)
        {
            present.ConstraintsList.Add(new KeywordConstraint(kind));
        }

        var optional = Optional(present);
        _ = f.Method(f.Block("", Tuple(Optional(a), f.Int), "optional", a), "Kind", a);

        var found = Assert.Single(Found(Tuple(optional, f.Int)));

        Assert.Same(isOptional ? optional : present, Assert.Single(found.ParametersList).Type);
    }

    [Fact]
    public void ATupleOfAnotherShapeIsNotFound()
    {
        _ = f.Method(f.Block("", Tuple(a, a), "same", a), "Kind");
        _ = f.Method(f.Block("", Tuple(a, f.Text), "text", a), "Kind");
        _ = f.Method(f.Block("", f.Of(f.Box, Tuple(a, f.Text)), "boxed", a), "Kind");

        Assert.All(
            [Tuple(f.Text, f.Int), Tuple(f.Int, f.Text, f.Text), f.Int, f.Of(f.Box, Tuple(f.Int, f.Int))],
            receiver => Assert.IsType<NotFoundResult>(Find(receiver)));
    }

    [Fact]
    public void ATupleWhoseElementBreaksAConstraintIsNotFound()
    {
        a.ConstraintsList.Add(new TypeConstraint(HandBuiltModel.Class("Other")));
        _ = f.Method(f.Block("", Tuple(a, f.Text), "constrained", a), "Kind");

        _ = Assert.IsType<NotFoundResult>(Find(Tuple(f.Int, f.Text)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheMoreSpecificTupleBlockWins(bool openFirst)
    {
        var whole = Free("T", 0);
        _ = f.Method(f.Block("", whole, "whole", whole), "Kind");
        Action[] declarations =
        [
            () => f.Method(f.Block("", Tuple(a, b), "open", a, b), "Kind"),
            () => f.Method(f.Block("", Tuple(f.Int, f.Text), "closed"), "Kind"),
        ];

        foreach(var declare in openFirst ? declarations : declarations.Reverse())
        {
            declare();
        }

        Assert.Equal("closed", Chosen(Tuple(f.Int, f.Text)));
        Assert.Equal("open", Chosen(Tuple(f.Int, f.Int)));
        Assert.Equal("whole", Chosen(Tuple(f.Int, f.Int, f.Int)));
    }

    private static TypeParameter Free(string name, int ordinal)
    {
        return new TypeParameter(name, ordinal, new Scope(null), null);
    }

    private TupleType Tuple(params IMistType[] elements)
    {
        return f.Binding.Built.Interner.GetOrCreateTupleType(elements);
    }

    private IMistType Optional(IMistType present)
    {
        return f.Binding.Built.Interner.GetOrCreateUnionType([present, f.Binding.Built.Type("Void")]);
    }

    private LookupResult Find(IMistType receiver)
    {
        return ExtensionLookup.Find(
            receiver, "Kind", MemberVisibility.InstanceOnly, f.Binding.Scope, allowProperties: true, f.Binding.Built.Model);
    }

    private IReadOnlyList<Method> Found(IMistType receiver)
    {
        return Assert.IsType<MethodGroupResult>(Find(receiver)).Methods;
    }

    private string Chosen(IMistType receiver)
    {
        return Assert.Single(ExtensionRanking.MostSpecific([.. Found(receiver)], method => method, f.Binding.Built.Interner)).ReceiverBlock!.CarrierName;
    }
}