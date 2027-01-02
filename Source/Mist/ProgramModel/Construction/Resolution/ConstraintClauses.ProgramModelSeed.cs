using Mist.Generated;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Resolution;

internal interface IConstraintBinder
{
    ITypeParameterConstraint Bind(ConstraintNode node, ITypeParameter target, TypeParameterConstraintKind? kind);
}

internal interface IConstraintSite : IConstraintBinder
{
    IEqualityComparer<ITypeParameter> Identity { get; }
    bool IsDependent(ITypeParameter target);
    void Attach(ITypeParameter target, AdhocRefinementConstraintWhereClauseNode clause);
    void Refine(IParameter value, AdhocRefinementConstraintWhereClauseNode clause);
    void InvalidStorage(EmptyStorageClauseWhereClauseNode clause);
    void Unknown(WhereClauseNode clause, string name);
    void Plain(AdhocRefinementConstraintWhereClauseNode clause);
    void DuplicatePredicate(AdhocRefinementConstraintWhereClauseNode clause);
    void DuplicateClause(GenericConstraintClauseWhereClauseNode clause);
    ITypeParameter? RenamedTarget(string name);
    IEnumerable<ITypeParameter> Targets();
    SyntaxNode? Declaration(ITypeParameter target);
    void Invalidate(ITypeParameter target);
    void Run(ConstraintBatch batch);
    bool IsPack(ITypeParameter target);
    IConstraintBinder PackScope(ITypeParameter target);
    void Append(ITypeParameter target, ITypeParameterConstraint bound);
    void Insert(ITypeParameter target, int position, ITypeParameterConstraint bound);
    void Remove(ITypeParameter target, int position);
    void DuplicateKeyword(ITypeParameter target, SyntaxNode? anchor, TypeParameterConstraintKind kind);
    void ValueBound(IMistType entity, SyntaxNode? anchor);
    void MultipleBases(ITypeParameter target, SyntaxNode? anchor);
    void StructBase(ITypeParameter target, SyntaxNode? anchor);
    void RedundantConstructor(ITypeParameter target, SyntaxNode? anchor);
    void Conflict(ITypeParameter target, SyntaxNode? anchor, TypeParameterConstraintKind left, TypeParameterConstraintKind right);
}

internal static class ConstraintClauses
{
    public static ITypeParameter? Find(string name, IReadOnlyList<ITypeParameter> types)
    {
        for(var i = 0; i < types.Count; i++)
        {
            if(types[i].Name == name)
            {
                return types[i];
            }
        }

        return null;
    }

    public static void Generic(IReadOnlyList<WhereClauseNode> clauses, IReadOnlyList<ITypeParameter> types, IConstraintSite site)
    {
        var batch = new ConstraintBatch(site);
        var ranges = new List<ConstraintRange>();
        foreach(var node in clauses)
        {
            if(node is GenericConstraintClauseWhereClauseNode clause)
            {
                var name = clause.Name.Lexeme;
                if(Find(name, types) is ITypeParameter target)
                {
                    ranges.Add(new ConstraintRange(clause, batch.Add(target, clause)));
                }
                else
                {
                    site.Unknown(clause, name);
                }
            }
        }

        site.Run(batch);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach(var entry in ranges)
        {
            var group = entry.Group;
            if(!names.Add(entry.Clause.Name.Lexeme))
            {
                site.Invalidate(group.Target);
                site.DuplicateClause(entry.Clause);
            }

            var count = 1 + entry.Clause.Constraints.Constraints.Length;
            group.Start = ConstraintValidation.Validate(group.Target, entry.Clause, group.Start, count, site);
        }
    }

    public static void Repeated(IReadOnlyList<WhereClauseNode> clauses, HashSet<WhereClauseNode> repeated)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach(var node in clauses)
        {
            if(node is AdhocRefinementConstraintWhereClauseNode clause && !names.Add(clause.Name.Lexeme))
            {
                _ = repeated.Add(clause);
            }
        }
    }

    public static void Refinements(IReadOnlyList<WhereClauseNode> clauses, IReadOnlyList<ITypeParameter> types,
        IReadOnlyList<IParameter>? values, bool allowsStorage, HashSet<WhereClauseNode> repeated, IConstraintSite site)
    {
        if(!allowsStorage)
        {
            foreach(var node in clauses)
            {
                if(node is EmptyStorageClauseWhereClauseNode storage)
                {
                    site.InvalidStorage(storage);
                }
            }
        }

        Repeated(clauses, repeated);
        foreach(var node in clauses)
        {
            if(node is AdhocRefinementConstraintWhereClauseNode clause)
            {
                if(repeated.Contains(clause))
                {
                    site.DuplicatePredicate(clause);
                }
                else
                {
                    Refine(clause, types, values, site);
                }
            }
        }
    }

    private static void Refine(AdhocRefinementConstraintWhereClauseNode clause, IReadOnlyList<ITypeParameter> types,
        IReadOnlyList<IParameter>? values, IConstraintSite site)
    {
        var name = clause.Name.Lexeme;
        if(Find(name, types) is ITypeParameter target)
        {
            if(site.IsDependent(target))
            {
                site.Attach(target, clause);
            }
            else
            {
                site.Plain(clause);
            }

            return;
        }

        if(values is IReadOnlyList<IParameter> parameters)
        {
            for(var i = 0; i < parameters.Count; i++)
            {
                if(parameters[i].Name == name)
                {
                    site.Refine(parameters[i], clause);
                    return;
                }
            }
        }

        site.Unknown(clause, name);
    }

    public static void Renamed(IReadOnlyList<WhereClauseNode> clauses, HashSet<WhereClauseNode> repeated, IConstraintSite site)
    {
        Repeated(clauses, repeated);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var primary = new ConstraintBatch(site);
        var recovery = new ConstraintBatch(site);
        foreach(var node in clauses)
        {
            if(node is GenericConstraintClauseWhereClauseNode clause && site.RenamedTarget(clause.Name.Lexeme) is ITypeParameter target)
            {
                if(names.Add(clause.Name.Lexeme))
                {
                    _ = primary.Add(target, clause);
                }
                else
                {
                    site.Invalidate(target);
                    _ = recovery.Add(target, clause);
                }
            }

            if(node is AdhocRefinementConstraintWhereClauseNode adhoc && !repeated.Contains(adhoc)
                && site.RenamedTarget(adhoc.Name.Lexeme) is ITypeParameter dependent && site.IsDependent(dependent))
            {
                site.Attach(dependent, adhoc);
            }
        }

        site.Run(primary);
        var seen = new HashSet<ITypeParameter>(site.Identity);
        foreach(var parameter in site.Targets())
        {
            if(seen.Add(parameter) && parameter.Constraints.Count > 0)
            {
                var anchor = primary.GroupFor(parameter)?.First ?? site.Declaration(parameter);
                _ = ConstraintValidation.Validate(parameter, anchor, 0, parameter.Constraints.Count, site);
            }
        }

        site.Run(recovery);
    }
}

internal readonly struct ConstraintRange
{
    public GenericConstraintClauseWhereClauseNode Clause { get; }
    public PendingBounds Group { get; }

    public ConstraintRange(GenericConstraintClauseWhereClauseNode clause, PendingBounds group)
    {
        Clause = clause;
        Group = group;
    }
}