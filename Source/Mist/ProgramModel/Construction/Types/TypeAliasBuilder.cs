using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Types;

internal sealed class TypeAliasBuilder
{
    private readonly ScopeResolver scopeResolver;
    private readonly BuilderContext context;
    private readonly HashSet<TypeAlias> building = [];

    public TypeAliasBuilder(BuilderContext context, ScopeResolver scopeResolver)
    {
        this.context = context;
        this.scopeResolver = scopeResolver;
    }

    /// <summary>
    /// Re-entrant: an alias whose target names a later-declared alias is completed on demand from
    /// <see cref="ScopeResolver.ExpandAlias(TypeAlias, IReadOnlyList{IMistType}?, Storm.Runtime.SyntaxNode?)"/>, so a
    /// second call for an already-built alias returns without work, and re-entering an alias
    /// still being built is the definition of a cycle -- reported at that alias's declaration,
    /// which resolves to an error type to stop the recursion.
    /// </summary>
    public void Build(TypeAlias typeDef)
    {
        if(typeDef.AliasedType is not null)
        {
            return;
        }

        if(!building.Add(typeDef))
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.CyclicTypeAlias, typeDef.DeclarationNode, null, new NameValue(MistType.StripArity(typeDef.Name)));
            typeDef.AliasedType = ErrorType.Instance;
            typeDef.IsFailed = true;
            return;
        }

        try
        {
            BuildCore(typeDef);
        }
        finally
        {
            _ = building.Remove(typeDef);
        }
    }

    private void BuildCore(TypeAlias typeDef)
    {
        var decl = typeDef.DeclarationNode;
        var modifiers = ModifierBuilder.Build(decl, context.Diagnostics, typeDef.DeclaringType);

        typeDef.Modifiers = modifiers;

        new ConstraintResolver(context, scopeResolver).Resolve(ResolvedClauses(decl.Constraints), typeDef.TypeParametersList, typeDef.Scope);

        var target = decl.Type is { RefinableSingleTypeExprs.Length: 0, First.Refinement: null }
            ? TargetName(decl.Type.First.Type) : null;
        var resolved = context.ProgramModel.ConstructorConstraintClosures.BindSubstitutionTarget(typeDef, typeDef.Scope, target, () => ResolveTarget(typeDef));
        SetAliasedType(typeDef, resolved);
    }

    /// <summary>
    /// An alias's adhoc refinement clauses register on its dependent type parameters as a class's do
    /// (adhoc-refinement-constraints Requirement 4.1), so a closing of the alias is judged against them; of its
    /// generic clauses only those carrying <c>stampable</c> are resolved.
    /// </summary>
    internal static ImmutableArray<WhereClauseNode> ResolvedClauses(ImmutableArray<WhereClauseNode> clauses)
    {
        return clauses.IsDefaultOrEmpty ? [] : clauses.Where(clause => clause switch
        {
            AdhocRefinementConstraintWhereClauseNode => true,
            GenericConstraintClauseWhereClauseNode generic => generic.Constraints.Constraints.Prepend(generic.Constraints.Constraint)
                .Any(constraint => constraint is StampableConstraintConstraintNode),
            _ => false,
        }).ToImmutableArray();
    }

    private IMistType ResolveTarget(TypeAlias typeDef)
    {
        var refinableExpr = typeDef.DeclarationNode.Type;

        if(refinableExpr.RefinableSingleTypeExprs.Length > 0)
        {
            // A union alias; each constituent may be refined.
            var constituents = new List<IMistType>(refinableExpr.RefinableSingleTypeExprs.Length + 1)
            {
                ResolvePossiblyRefined(refinableExpr.First, typeDef)
            };

            foreach(var constituent in refinableExpr.RefinableSingleTypeExprs)
            {
                constituents.Add(ResolvePossiblyRefined(constituent, typeDef));
            }

            context.ProgramModel.CompositeApplications.Record(CompositeKind.Union, constituents, refinableExpr, typeDef.Scope);
            return context.ProgramModel.TypeInterner.GetOrCreateUnionType(constituents);
        }

        return ResolvePossiblyRefined(refinableExpr.First, typeDef);
    }

    private static SingleTypeRefNode? TargetName(SingleTypeRefNode type)
    {
        return type switch
        {
            NamedSingleTypeRefSingleTypeRefNode { ArrayRank: null, Optional: null } => type,
            NestedGenericSingleTypeRefSingleTypeRefNode { ArrayRank: null, Optional: null } => type,
            ParenthesizedTypeRefSingleTypeRefNode { ArrayRank: null, Optional: null, Inner: { SingleTypeRefs.Length: 0 } inner }
                => TargetName(inner.First),
            _ => null,
        };
    }

    /// <summary>
    /// A cycle detected while resolving the target has already assigned <see cref="ErrorType"/>
    /// to THIS alias and reported it; overwriting that with the resolution result would let the
    /// cyclic alias masquerade as its (error-tainted) target.
    /// </summary>
    private static void SetAliasedType(TypeAlias typeDef, IMistType resolved)
    {
        typeDef.AliasedType ??= resolved;
    }

    private IMistType ResolvePossiblyRefined(RefinableSingleTypeExprNode node, TypeAlias alias)
    {
        var resolution = scopeResolver.ResolveWithFailure(node.Type, alias.Scope);
        alias.IsFailed |= resolution.IsFailed;
        var baseType = resolution.Type;

        if(node.Refinement is not null)
        {
            return TypeInterner.CreateRefinedType(baseType, node.Refinement, alias.Name);
        }

        return baseType;
    }
}