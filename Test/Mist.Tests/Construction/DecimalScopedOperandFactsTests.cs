using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

public sealed class DecimalScopedOperandFactsTests
{
    [Fact]
    [Trait("Tier", "2")]
    public void FalseGuardFactsIntersectOnlyInTheirContainingScopes()
    {
        var numeric = new ClassType("Decimal", "Standard", new Scope(null), null, null);
        var local = new LocalVariable("amount", numeric);
        var read = new LocalReferenceExpression(HandBuiltModel.Node(), local);
        var root = new BindingContext(new BodyScope(new Scope(null)), null);
        var outerScope = new BodyScope(root.Scope);
        DecimalOperandFacts.Narrow(root, outerScope, local, ComparisonKind.LessThan,
            HandBuiltModel.Literal(numeric, 1.25m), holds: false);
        var outer = new BindingContext(outerScope, null, root);
        var innerScope = new BodyScope(outer.Scope);
        DecimalOperandFacts.Narrow(outer, innerScope, local, ComparisonKind.GreaterThan,
            HandBuiltModel.Literal(numeric, 2.5m), holds: false);
        DecimalOperandFacts.Narrow(outer, innerScope, local, ComparisonKind.Equal,
            HandBuiltModel.Literal(numeric, 2m), holds: false);
        var inner = new BindingContext(innerScope, null, outer);
        var sibling = new BindingContext(new BodyScope(outer.Scope), null, outer);
        var probes = new[] { 1m, 1.25m, 2m, 2.5m, 3m };

        Assert.Equal(new[] { 1.25m, 2.5m }, admittedProbes(inner));
        Assert.Equal(new[] { 1.25m, 2m, 2.5m, 3m }, admittedProbes(outer));
        Assert.Equal(new[] { 1.25m, 2m, 2.5m, 3m }, admittedProbes(sibling));
        Assert.Equal(probes, admittedProbes(root));

        decimal[] admittedProbes(BindingContext context)
        {
            var facts = DecimalOperandFacts.For(context, context.Scope, read);
            return probes.Where(value => facts.Contains(new LiteralValue(value, numeric.FullyQualifiedName))).ToArray();
        }
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void MutableReadsCannotUseHeldDecimalFacts(bool isRef, bool assigned)
    {
        var numeric = new ClassType("Decimal", "Standard", new Scope(null), null, null);
        var mutable = new LocalVariable("amount", numeric) { IsRef = isRef };
        var stable = new LocalVariable("stable", numeric);
        var scope = new BodyScope(new Scope(null));
        var context = new BindingContext(scope, null)
        {
            AssignedLocals = assigned ? new HashSet<string> { mutable.Name } : new HashSet<string>(),
        };
        var held = new LiteralValue(1.25m, numeric.FullyQualifiedName);
        var zero = new LiteralValue(0m, numeric.FullyQualifiedName);
        var exact = RealSet.Exactly(RealKind.Decimal, held)!;
        context.DecimalFacts[scope] = new Dictionary<LocalVariable, RealSet>
        {
            [mutable] = exact,
            [stable] = exact,
        };

        var mutableFacts = DecimalOperandFacts.For(context, scope, new LocalReferenceExpression(HandBuiltModel.Node(), mutable));
        var stableFacts = DecimalOperandFacts.For(context, scope, new LocalReferenceExpression(HandBuiltModel.Node(), stable));

        Assert.True(mutableFacts.Contains(zero));
        Assert.True(mutableFacts.Contains(held));
        Assert.False(stableFacts.Contains(zero));
        Assert.True(stableFacts.Contains(held));
    }
}