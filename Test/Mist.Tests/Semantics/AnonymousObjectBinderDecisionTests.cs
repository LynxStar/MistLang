using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

// Tier 2: AnonymousObjectBinder's chain through the expression and postfix binders, over hand-built
// syntax fragments and hand-built types; nothing upstream of binding runs.
[Trait("Tier", "2")]
public sealed class AnonymousObjectBinderDecisionTests
{
    private readonly BindingFragments f = new();

    /// <summary>
    /// A projection is named by the member it ends in (anonymous-types requirement 1.3), and a
    /// conditional access `r?.P` ends in the member `P` just as `r.P` does, as in C#'s anonymous types.
    /// </summary>
    [Fact]
    public void AConditionalAccessProjectionIsNamedForTheMemberItReads()
    {
        var owner = HandBuiltModel.Class("Receiver");
        owner.PropertiesList.Add(new Property("P", f.Built.Type("Int32"), DeclarationFragments.Public) { DeclaringType = owner });
        f.Register(owner);
        _ = f.Local("r", new UnionType([owner, f.Built.Type("Void")]));
        var projection = BindingFragments.At<PostfixNode>();
        projection.Target = BindingFragments.Identifier("r");
        projection.Suffix = [new OptionalMemberAccessSuffixPostfixSuffixNode { Name = BindingFragments.Token("P") }];

        var bound = Assert.IsType<AnonymousObjectExpression>(
            AnonymousObjectBinder.Bind(Literal(new ProjectedAnonymousPropertyAnonymousPropertyNode { Projection = projection }), f.Binding, f.Builder));

        Assert.Equal(["P"], bound.AnonymousType.MemberNames);
        var value = Assert.IsType<MemberAccessExpression>(Assert.Single(bound.Values));
        Assert.False(value.IsFailed);
        Assert.Same(value.Type, Assert.Single(bound.AnonymousType.Fields).Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    /// <summary>
    /// A projection with no access suffix is named only when it is a bare identifier; a literal or a
    /// parenthesized identifier has no name to borrow (requirement 10.2, MIST0416). The name is decided
    /// before any value binds, so the refusal is the literal's only report: the member written after it,
    /// whose value names nothing declared, is never bound.
    /// </summary>
    [Theory]
    [InlineData("literal")]
    [InlineData("parenthesized identifier")]
    public void AProjectionWithNoNameToBorrowRefusesTheLiteralBeforeBindingAnyValue(string form)
    {
        _ = f.Local("city", f.Built.Type("String"));
        var projection = BindingFragments.At<PostfixNode>();
        projection.Target = form == "literal"
            ? new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = BindingFragments.Token("42") }
            : new ParenthesizedExpressionPrimaryNode { Inner = BindingFragments.Expression(BindingFragments.Identifier("city")) };
        var later = new ExplicitAnonymousPropertyAnonymousPropertyNode
        {
            Name = BindingFragments.Token("V"),
            Value = BindingFragments.Expression(BindingFragments.Identifier("missing")),
        };

        _ = Assert.IsType<ErrorExpression>(AnonymousObjectBinder.Bind(
            Literal(new ProjectedAnonymousPropertyAnonymousPropertyNode { Projection = projection }, later), f.Binding, f.Builder));

        var refusal = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0416", refusal.Number.Value);
        Assert.Equal(31, refusal.Position().Start.Column);
    }

    /// <summary>
    /// An anonymous literal declares no shape, so a member's value binds with no target type even where
    /// the literal itself has one: a bare `default` member cannot borrow the outer type and is reported
    /// (MIST0379), whether that outer target was sound or already failed, and the member's type is the
    /// error type (requirement 10.5). The outer target is back in force once the literal is bound.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMemberValueBindsWithoutTheLiteralsOwnTargetType(bool outerFailed)
    {
        var outer = f.Built.Type("Int32");
        var member = new ExplicitAnonymousPropertyAnonymousPropertyNode
        {
            Name = BindingFragments.Token("V"),
            Value = BindingFragments.Expression(BindingFragments.At<DefaultLiteralExpressionPrimaryNode>()),
        };

        AnonymousObjectExpression bound;
        using(f.Binding.PushTargetType(outer, outerFailed))
        {
            bound = Assert.IsType<AnonymousObjectExpression>(AnonymousObjectBinder.Bind(Literal(member), f.Binding, f.Builder));

            Assert.Same(outer, f.Binding.TargetType);
            Assert.Equal(outerFailed, f.Binding.TargetTypeIsFailed);
        }

        Assert.Equal(["V"], bound.AnonymousType.MemberNames);
        _ = Assert.IsType<ErrorExpression>(Assert.Single(bound.Values));
        Assert.Same(ErrorType.Instance, Assert.Single(bound.AnonymousType.Fields).Type);
        Assert.Equal("MIST0379", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMemberRepeatingAnEarlierNameIsRefusedAtTheRepeat(bool projected)
    {
        var integer = f.Built.Type("Int32");
        _ = f.Local("first", integer);
        _ = f.Local("X", integer);

        var refused = Assert.IsType<ErrorExpression>(AnonymousObjectBinder.Bind(
            Literal(Explicit("X", "first"), projected ? Projected("X", 50) : Explicit("X", "first", 50)), f.Binding, f.Builder));

        Assert.Equal(["first", projected ? "X" : "first"], refused.Children.Select(value => Assert.IsType<LocalReferenceExpression>(value).Local.Name));
        var refusal = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0688", refusal.Number.Value);
        Assert.Contains("'X'", refusal.Message);
        Assert.Equal(51, refusal.Position().Start.Column);
    }

    [Fact]
    public void MemberNamesDifferingOnlyInCaseAreDistinct()
    {
        _ = f.Local("x", f.Built.Type("Int32"));

        var bound = Assert.IsType<AnonymousObjectExpression>(
            AnonymousObjectBinder.Bind(Literal(Explicit("X", "x"), Projected("x")), f.Binding, f.Builder));

        Assert.Equal(["X", "x"], bound.AnonymousType.MemberNames);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private static ExplicitAnonymousPropertyAnonymousPropertyNode Explicit(string name, string local, int offset = 30)
    {
        var member = BindingFragments.At<ExplicitAnonymousPropertyAnonymousPropertyNode>(offset);
        member.Name = BindingFragments.Token(name);
        member.Value = BindingFragments.Expression(BindingFragments.Identifier(local));
        return member;
    }

    private static ProjectedAnonymousPropertyAnonymousPropertyNode Projected(string local, int offset = 30)
    {
        var projection = BindingFragments.At<PostfixNode>(offset);
        projection.Target = BindingFragments.Identifier(local);
        var member = BindingFragments.At<ProjectedAnonymousPropertyAnonymousPropertyNode>(offset);
        member.Projection = projection;
        return member;
    }

    private static AnonymousTypeExpressionPrimaryNode Literal(AnonymousPropertyNode first, params AnonymousPropertyNode[] rest)
    {
        var node = BindingFragments.At<AnonymousTypeExpressionPrimaryNode>(10);
        node.Properties = new AnonymousPropertyListNode { AnonymousProperty = first, AnonymousPropertys = [.. rest] };
        return node;
    }
}