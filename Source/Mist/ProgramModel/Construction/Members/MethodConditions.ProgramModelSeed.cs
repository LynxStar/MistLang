using System.Collections.Immutable;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Construction.Members;

internal interface IMethodConditionSite
{
    ITypeParameter CopiedSlot(IMemberType owner);
    ITypeParameter Condition(ITypeParameter enclosing, OwnershipKind? mode, bool keepsBounds);
    void Declare(ITypeParameter condition);
    void Resolve(IReadOnlyList<GenericConstraintClauseWhereClauseNode> clauses, ITypeParameter condition);
    void Assume(ITypeParameter condition);
}

internal sealed class MethodConditions
{
    private readonly List<ITypeParameter> conditions;

    public bool IsOmitted { get; private set; }
    public ImmutableArray<WhereClauseNode> Remaining { get; private set; }
    public IReadOnlyList<ITypeParameter> Conditions => conditions;

    private MethodConditions(ImmutableArray<WhereClauseNode> clauses)
    {
        conditions = new List<ITypeParameter>();
        Remaining = clauses;
    }

    public static MethodConditions Select(CopyAccess access, ImmutableArray<WhereClauseNode> clauses, IMemberType? owner,
        IReadOnlyList<ITypeParameter> own, IMethodReturnFacts facts, IMethodConditionSite site)
    {
        var plan = new MethodConditions(clauses);
        if(owner is IMemberType container)
        {
            if(access == CopyAccess.WhereCopied)
            {
                var copied = site.CopiedSlot(container);
                site.Declare(copied);
                site.Assume(copied);
                plan.conditions.Add(copied);
            }

            if(!clauses.IsDefaultOrEmpty)
            {
                plan.Prove(container, own, facts, site);
                if(!plan.IsOmitted)
                {
                    plan.Enclose(container, own, facts, site);
                }
            }
        }

        return plan;
    }

    private void Prove(IMemberType owner, IReadOnlyList<ITypeParameter> own, IMethodReturnFacts facts, IMethodConditionSite site)
    {
        if(facts.DisciplineSlot(owner) is ITypeParameter slot && ConstraintClauses.Find(slot.Name, own) is null)
        {
            foreach(var node in Remaining)
            {
                if(node is GenericConstraintClauseWhereClauseNode clause && clause.Name.Lexeme == slot.Name && IsBareOwned(clause))
                {
                    if(facts.ProjectedOwnership(slot) is not OwnershipKind.Owned)
                    {
                        IsOmitted = true;
                        return;
                    }

                    var proven = site.Condition(slot, OwnershipKind.Owned, false);
                    site.Resolve([clause], proven);
                    conditions.Add(proven);
                    Remaining = Remaining.Remove(clause);
                }
            }
        }
    }

    private void Enclose(IMemberType owner, IReadOnlyList<ITypeParameter> own, IMethodReturnFacts facts, IMethodConditionSite site)
    {
        var clauses = Remaining;
        var seen = new List<ITypeParameter>();
        foreach(var node in clauses)
        {
            if(node is GenericConstraintClauseWhereClauseNode clause
                && ConstraintClauses.Find(clause.Name.Lexeme, owner.TypeParameters) is ITypeParameter enclosing
                && !seen.Contains(enclosing) && ConstraintClauses.Find(enclosing.Name, own) is null)
            {
                seen.Add(enclosing);
                var group = Named(clauses, enclosing.Name);
                var condition = site.Condition(enclosing, facts.ProjectedOwnership(enclosing), true);
                site.Declare(condition);
                site.Resolve(group, condition);
                conditions.Add(condition);
                site.Assume(condition);
                foreach(var consumed in group)
                {
                    Remaining = Remaining.Remove(consumed);
                }
            }
        }
    }

    private static List<GenericConstraintClauseWhereClauseNode> Named(ImmutableArray<WhereClauseNode> clauses, string name)
    {
        var named = new List<GenericConstraintClauseWhereClauseNode>();
        foreach(var node in clauses)
        {
            if(node is GenericConstraintClauseWhereClauseNode clause && clause.Name.Lexeme == name)
            {
                named.Add(clause);
            }
        }

        return named;
    }

    private static bool IsBareOwned(GenericConstraintClauseWhereClauseNode clause)
    {
        return clause.Constraints.Constraint is OwnedConstraintConstraintNode && clause.Constraints.Constraints.IsDefaultOrEmpty;
    }
}