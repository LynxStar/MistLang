using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class TypeAliasClauseSelectionTests
{
    [Fact]
    public void EveryAdhocClauseIsResolvedInItsWrittenOrderRepeatsIncluded()
    {
        var first = AliasClauses.Adhoc("N", 12);
        var other = AliasClauses.Adhoc("M", 30);
        var repeat = AliasClauses.Adhoc("N", 48);

        var resolved = TypeAliasBuilder.ResolvedClauses([first, other, repeat]);

        Assert.Equal(new WhereClauseNode[] { first, other, repeat }, resolved);
    }

    [Fact]
    public void OfTheGenericClausesOnlyThoseCarryingStampableAreResolved()
    {
        var stampable = AliasClauses.Generic("T", 12, new ClassConstraintConstraintNode(), new StampableConstraintConstraintNode());
        var plain = AliasClauses.Generic("U", 30, new ClassConstraintConstraintNode());
        var adhoc = AliasClauses.Adhoc("N", 48);

        var resolved = TypeAliasBuilder.ResolvedClauses([plain, stampable, adhoc]);

        Assert.Equal(new WhereClauseNode[] { stampable, adhoc }, resolved);
    }

    [Fact]
    public void NoClausesResolveNothing()
    {
        Assert.Empty(TypeAliasBuilder.ResolvedClauses(default));
        Assert.Empty(TypeAliasBuilder.ResolvedClauses(ImmutableArray<WhereClauseNode>.Empty));
    }
}

[Trait("Tier", "2")]
public sealed class TypeAliasRefinementRegistrationTests
{
    [Fact]
    public void AnAliasAdhocClauseIsStashedOnItsDependentTypeParameter()
    {
        var f = new BindingFragments();
        var clause = AliasClauses.Adhoc("N", 12);
        var (alias, dependent) = Alias(f, clause);

        new TypeAliasBuilder(f.Builder, f.Builder.Resolver).Build(alias);

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.Same(clause.Predicate, dependent.RefinementNode);
        Assert.Same(f.Built.Type("Int32"), alias.AliasedType);
    }

    [Fact]
    public void ASecondAdhocClauseOnAnAliasIsRefusedAndTheFirstStays()
    {
        var f = new BindingFragments();
        var first = AliasClauses.Adhoc("N", 12);
        var second = AliasClauses.Adhoc("N", 30);
        var (alias, dependent) = Alias(f, first, second);

        new TypeAliasBuilder(f.Builder, f.Builder.Resolver).Build(alias);

        var finding = Assert.Single(f.Diagnostics.Admitted);
        Assert.Equal("MIST0639", finding.Number.Value);
        Assert.Equal(new SlotValue[] { new NameValue("N") }, finding.Arguments);
        Assert.Equal(DiagnosticHelper.ResolveLocation(second).Location, finding.Location);
        Assert.Same(first.Predicate, dependent.RefinementNode);
    }

    private static (TypeAlias Alias, TypeParameter Dependent) Alias(BindingFragments f, params WhereClauseNode[] clauses)
    {
        var declaration = BindingFragments.At<TypeAliasDeclarationNode>(4);
        declaration.Type = new RefinableTypeExpressionNode { First = new RefinableSingleTypeExprNode { Type = BindingFragments.TypeName("Int32").First } };
        declaration.Constraints = [.. clauses];
        var alias = new TypeAlias("Small", "Probe", f.Types, null, declaration);
        var dependent = new TypeParameter("N", 0, alias.Scope, null) { IsDependent = true };
        alias.TypeParametersList.Add(dependent);
        return (alias, dependent);
    }
}

file static class AliasClauses
{
    public static GenericConstraintClauseWhereClauseNode Generic(string name, int offset, params ConstraintNode[] constraints)
    {
        var clause = BindingFragments.At<GenericConstraintClauseWhereClauseNode>(offset);
        clause.Name = BindingFragments.Token(name);
        clause.Constraints = new ConstraintListNode { Constraint = constraints[0], Constraints = [.. constraints.Skip(1)] };
        return clause;
    }

    public static AdhocRefinementConstraintWhereClauseNode Adhoc(string name, int offset)
    {
        var clause = BindingFragments.At<AdhocRefinementConstraintWhereClauseNode>(offset);
        clause.Name = BindingFragments.Token(name);
        clause.Predicate = BindingFragments.At<AndPatternNode>(offset + 2);
        return clause;
    }
}