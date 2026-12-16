using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class TypeAliasConstraintRegistrationTests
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
        Assert.Equal("MIST0642", finding.Number.Value);
        Assert.Equal(new SlotValue[] { new NameValue("N") }, finding.Arguments);
        Assert.Equal(DiagnosticHelper.ResolveLocation(second).Location, finding.Location);
        Assert.Same(first.Predicate, dependent.RefinementNode);
    }

    [Fact]
    public void GenericAndAdhocClausesAreBothRegisteredOnAnAlias()
    {
        var f = new BindingFragments();
        var predicate = AliasClauses.Adhoc("N", 30);
        var (alias, dependent) = Alias(f, AliasClauses.Generic("T", 12, new StructConstraintConstraintNode()), predicate);
        var parameter = new TypeParameter("T", 1, alias.Scope, alias);
        alias.TypeParametersList.Add(parameter);

        new TypeAliasBuilder(f.Builder, f.Builder.Resolver).Build(alias);

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.Equal(TypeParameterConstraintKind.Struct, Assert.Single(parameter.ConstraintsList).Kind);
        Assert.Same(predicate.Predicate, dependent.RefinementNode);
    }

    [Theory]
    [InlineData("T", "MIST0339")]
    [InlineData("Q", "MIST0338")]
    public void AGenericAliasClauseIsValidatedAtItsDeclaration(string target, string number)
    {
        var f = new BindingFragments();
        var clause = AliasClauses.Generic(target, 12, new ClassConstraintConstraintNode(), new StructConstraintConstraintNode());
        var (alias, _) = Alias(f, clause);
        alias.TypeParametersList.Add(new TypeParameter("T", 1, alias.Scope, alias));

        new TypeAliasBuilder(f.Builder, f.Builder.Resolver).Build(alias);

        var finding = Assert.Single(f.Diagnostics.Admitted);
        Assert.Equal(number, finding.Number.Value);
        Assert.Equal(DiagnosticHelper.ResolveLocation(clause).Location, finding.Location);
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