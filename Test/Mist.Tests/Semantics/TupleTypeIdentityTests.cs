// Tuple identity and assignability, asserted on the model: two declarations of the same shape print
// the same whether or not they share an interned instance.

using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class TupleTypeIdentityTests
{
    [Fact]
    public void ATupleLiteralIsTypedByTheInternedStructuralTuple_NeverByANamedOne()
    {
        var literal = Assert.IsType<TupleLiteralExpression>(new TypeResolutionFragments().Declare("var probe = (x: 3, y: 4);").Initializer);

        _ = Assert.IsType<TupleType>(literal.Type);
        Assert.Equal(["x", "y"], literal.ElementNames);
    }

    [Fact]
    public void ANamedTupleIsNotInterned_ButItsUnderlyingIs()
    {
        var f = new TypeResolutionFragments();
        var named = Assert.IsType<NamedTupleType>(f.Resolve("(int x, int y)"));
        var again = Assert.IsType<NamedTupleType>(f.Resolve("(int x, int y)"));

        Assert.NotSame(named, again);
        Assert.Same(named.Underlying, again.Underlying);
    }

    [Fact]
    public void ANamedTuplesUnderlyingIsTheSameInstanceAsTheEquivalentUnnamedDeclaration()
    {
        var f = new TypeResolutionFragments();
        var named = Assert.IsType<NamedTupleType>(f.Resolve("(int x, int y)"));

        Assert.Same(named.Underlying, f.Resolve("(int, int)"));
    }

    [Fact]
    public void ANamedTupleIsTheSameTypeAsItsShape_InBothDirections()
    {
        var f = new TypeResolutionFragments();
        var first = f.Resolve("(int x, int y)");
        var second = f.Resolve("(int, int)");

        Assert.True(ConversionRelation.IsIdentity(first, second));
        Assert.True(ConversionRelation.IsWithin(first, second));
        Assert.True(ConversionRelation.IsWithin(second, first));
    }

    [Fact]
    public void ATupleIsWithinAnotherWhereverItsElementsAre()
    {
        var f = new TypeResolutionFragments();
        var first = f.Resolve("(byte, string)");
        var second = f.Resolve("(int, string)");

        Assert.True(ConversionRelation.IsWithin(first, second));
        Assert.False(ConversionRelation.IsWithin(second, first));
    }

    [Fact]
    public void TuplesOfDifferentArity_AreUnrelated()
    {
        var f = new TypeResolutionFragments();
        var first = f.Resolve("(int, string, int)");
        var second = f.Resolve("(int, string)");

        Assert.False(ConversionRelation.IsWithin(first, second));
        Assert.False(ConversionRelation.IsWithin(second, first));
    }

    /// <summary>
    /// A target-typed <c>new()</c> has no type of its own, so it binds ONLY if the element target reached
    /// it. Which makes this the one element form that distinguishes a pushed target from an ignored one.
    /// </summary>
    [Fact]
    public void ATargetTypedElementTakesTheTargetsElementType()
    {
        var f = new TypeResolutionFragments();
        var greeter = HandBuiltModel.Class("Greeter");
        greeter.ConstructorsList.Add(new Constructor("Greeter", greeter, [], DeclarationFragments.Public) { DeclaringType = greeter });
        f.Binding.Register(greeter);
        var literal = Assert.IsType<TupleLiteralExpression>(f.Declare("(int, Greeter) built = (1, new());").Initializer);

        Assert.Equal("Probe.Greeter", literal.Elements[1].Type.FullyQualifiedName);
    }

    [Fact]
    public void ALiteralKeepsItsOwnElementTypes_WhereTheTargetsAreMerelyWider()
    {
        var declaration = new TypeResolutionFragments().Declare("(long, unknown) widened = (1, \"a\");");
        var literal = Assert.IsType<TupleLiteralExpression>(declaration.Initializer);
        var elements = Assert.IsType<TupleType>(literal.Type).ElementTypes;

        Assert.Equal(["Standard.Int32", "Standard.String"], elements.Select(e => e.FullyQualifiedName));
        Assert.Equal("(Int64, unknown)", declaration.Local.Type.Name);
    }

    [Fact]
    public void ANestedTupleLiteralIsTypedByANestedInternedTuple()
    {
        var literal = Assert.IsType<TupleLiteralExpression>(new TypeResolutionFragments().Declare("var probe = ((1, 2), \"label\");").Initializer);
        var elements = Assert.IsType<TupleType>(literal.Type).ElementTypes;

        Assert.Equal(2, Assert.IsType<TupleType>(elements[0]).ElementTypes.Count);
    }
}