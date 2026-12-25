using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class DependentPredicateBindingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADependentWhereBindsAgainstTheValueTypeBeneathItsDomain(bool aliased)
    {
        var fragments = new BindingFragments();
        var integer = fragments.Built.Type("Int32");
        var owner = new ClassType("Slot<>", "Probe", fragments.Types, null, null);
        _ = fragments.Built.Model.RegisterType(owner);
        var slot = new TypeParameter("N", 0, owner.Scope, owner)
        {
            IsDependent = true,
            Domain = aliased
                ? new TypeAlias("PositiveInt", "Probe", fragments.Types, null, new TypeAliasDeclarationNode())
                {
                    AliasedType = HandBuiltModel.Refined(integer, "PositiveInt"),
                }
                : integer,
            RefinementNode = LessThan("10"),
        };
        owner.TypeParametersList.Add(slot);
        var domain = slot.Domain;

        PredicateBinder.BindAll(fragments.Built.Model, fragments.Builder);

        var comparison = Assert.IsType<ComparisonPattern>(slot.Refinement);
        Assert.Same(integer, comparison.NarrowedType);
        Assert.Same(domain, slot.Domain);
        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
    }

    private static AndPatternNode LessThan(string bound)
    {
        var literal = BindingFragments.At<IntegerLiteralExpressionPrimaryNode>();
        literal.IntegerLiteral = BindingFragments.Token(bound);
        var expression = (AssignmentFormExpressionNode)BindingFragments.Expression(literal);
        return new AndPatternNode
        {
            Left = new DirectPatternUnaryPatternNode
            {
                Primary = new LessThanRelationalPatternPrimaryPatternNode { Constant = BitwiseSyntax.Bound(expression.Assignment.Target) },
            },
        };
    }
}