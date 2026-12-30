using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class AnonymousTypeResolutionTests
{
    [Fact]
    public void AMemberTakesTheTypeOfTheValueWrittenForIt()
    {
        var f = new BindingFragments();
        var anonymous = TypeOf(f, """new { N = 1, S = "s" }""");

        Assert.Equal(["N", "S"], anonymous.MemberNames);
        Assert.Equal(
            ["Standard.Int32", "Standard.String"],
            anonymous.Fields.Select(field => field.Type.FullyQualifiedName));
    }

    [Fact]
    public void AMemberIsReachableByName()
    {
        var f = new BindingFragments();
        var type = f.Built.Interner.GetOrCreateAnonymousType(["N"], [f.Built.Type("Int32")]);
        _ = f.Local("v", type);

        var read = PostfixBinder.BindPostfix(ParsedSyntax.Postfix("v.N"), f.Binding, f.Builder);

        Assert.Equal("Standard.Int32", read.Type.FullyQualifiedName);
    }

    [Fact]
    public void TwoLiteralsOfOneShapeReachTheSameInternedType()
    {
        var f = new BindingFragments();

        Assert.Same(TypeOf(f, "new { X = 1, Y = 2 }"), TypeOf(f, "new { X = 1, Y = 2 }"));
    }

    [Theory]
    [InlineData("new { Y = 2, X = 1 }")]
    [InlineData("new { X = 1, Z = 2 }")]
    public void ALiteralOfAnotherShapeReachesAnotherType(string second)
    {
        var f = new BindingFragments();

        Assert.NotSame(TypeOf(f, "new { X = 1, Y = 2 }"), TypeOf(f, second));
    }

    [Fact]
    public void AProjectedMemberTakesTheNameOfTheIdentifierProjected()
    {
        var f = new BindingFragments();
        _ = f.Local("city", f.Built.Type("String"));

        Assert.Equal(["city"], TypeOf(f, "new { city }").MemberNames);
    }

    [Fact]
    public void AProjectedMemberTakesTheNameOfTheMemberAccessTail()
    {
        var f = new BindingFragments();
        var holder = HandBuiltModel.Class("Holder");
        ClosingFragments.AddProperty(holder, "Name", f.Built.Type("String"), automatic: true, isStatic: false);
        _ = f.Local("held", holder);

        Assert.Equal(["Name"], TypeOf(f, "new { held.Name }").MemberNames);
    }

    [Fact]
    public void AProjectionEndingInNoName_IsRefused()
    {
        var f = new BindingFragments();
        var holder = HandBuiltModel.Class("Holder");
        _ = BindingFragments.Member(holder, "Count", f.Built.Type("Int32"));
        _ = f.Local("held", holder);

        _ = Assert.IsType<ErrorExpression>(Bind(f, "new { held.Count() }"));
        var error = Assert.Single(f.Diagnostics.ToImmutableArray(), d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal("MIST0416", error.Number.Value);
    }

    private static AnonymousType TypeOf(BindingFragments f, string text)
    {
        return Assert.IsType<AnonymousObjectExpression>(Bind(f, text)).AnonymousType;
    }

    private static Expression Bind(BindingFragments f, string text)
    {
        var node = Assert.IsType<AnonymousTypeExpressionPrimaryNode>(ParsedSyntax.Postfix(text).Target);
        return AnonymousObjectBinder.Bind(node, f.Binding, f.Builder);
    }
}