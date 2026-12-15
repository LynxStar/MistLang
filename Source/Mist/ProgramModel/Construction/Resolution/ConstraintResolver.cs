using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed class ConstraintResolver
{
    private readonly BuilderContext context;
    private readonly ScopeResolver scopeResolver;

    public ConstraintResolver(BuilderContext context, ScopeResolver scopeResolver)
    {
        this.context = context;
        this.scopeResolver = scopeResolver;
    }

    /// <summary>
    /// Adhoc refinement constraints target dependent type parameters only.
    /// </summary>
    public void Resolve(ImmutableArray<WhereClauseNode> whereClauses, IReadOnlyList<TypeParameter> typeParameters, Scope scope)
    {
        Resolve(whereClauses, typeParameters, parameters: null, scope);
    }

    public void Resolve(
        ImmutableArray<WhereClauseNode> whereClauses,
        IReadOnlyList<TypeParameter> typeParameters,
        IReadOnlyList<Parameter>? parameters,
        Scope scope)
    {
        ResolveGeneric(whereClauses, typeParameters, scope);
        ResolveRefinements(whereClauses, typeParameters, parameters);
    }

    internal void ResolveGeneric(
        ImmutableArray<WhereClauseNode> whereClauses, IReadOnlyList<TypeParameter> typeParameters, Scope scope)
    {
        if(whereClauses.IsDefaultOrEmpty)
        {
            return;
        }

        var generic = whereClauses.OfType<GenericConstraintClauseWhereClauseNode>().ToList();
        var targets = new List<(TypeParameter Target, ConstraintListNode List)>();
        foreach(var clause in generic)
        {
            var name = clause.Name.Lexeme;
            if(FindTypeParameter(name, typeParameters) is { } target)
            {
                targets.Add((target, clause.Constraints));
            }
            else
            {
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.UnresolvedConstraintTarget, clause, null, new NameValue(name));
            }
        }

        ResolveWhereConstraints(targets, scope);

        foreach(var typeParam in typeParameters)
        {
            if(typeParam.ConstraintsList.Count > 0)
            {
                ValidateConstraints(typeParam, generic.Find(clause => clause.Name.Lexeme == typeParam.Name) ?? DeclarationOf(typeParam));
            }
        }
    }

    internal void ResolveRefinements(
        ImmutableArray<WhereClauseNode> whereClauses, IReadOnlyList<TypeParameter> typeParameters, IReadOnlyList<Parameter>? parameters)
    {
        if(whereClauses.IsDefaultOrEmpty)
        {
            return;
        }

        var repeated = RepeatedRefinements(whereClauses);
        foreach(var adhoc in whereClauses.OfType<AdhocRefinementConstraintWhereClauseNode>())
        {
            if(repeated.Contains(adhoc))
            {
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.DuplicateRefinementConstraint, adhoc, null, new NameValue(adhoc.Name.Lexeme));
            }
            else
            {
                ResolveAdhocRefinement(adhoc, typeParameters, parameters);
            }
        }
    }

    /// <summary>
    /// A clone's where clauses, which name its source's type parameters. Each constrains the clone's own
    /// parameter it is bound to; one over a parameter the newtype binds to a type is judged where the newtype
    /// names its source, as any construction's is, and has nothing here to constrain.
    /// </summary>
    public void ResolveRenamed(ImmutableArray<WhereClauseNode> whereClauses, IReadOnlyDictionary<string, TypeParameter> targets, Scope scope)
    {
        if(whereClauses.IsDefaultOrEmpty)
        {
            return;
        }

        var repeated = RepeatedRefinements(whereClauses);
        var constraints = new List<(TypeParameter Target, ConstraintListNode List)>();

        foreach(var clause in whereClauses)
        {
            switch(clause)
            {
                case GenericConstraintClauseWhereClauseNode generic when targets.TryGetValue(generic.Name.Lexeme, out var target):
                    constraints.Add((target, generic.Constraints));
                    break;

                case AdhocRefinementConstraintWhereClauseNode adhoc when !repeated.Contains(adhoc) && targets.TryGetValue(adhoc.Name.Lexeme, out var target):
                    target.RefinementNode = adhoc.Predicate;
                    break;
            }
        }

        ResolveWhereConstraints(constraints, scope);

        foreach(var target in targets.Values.Distinct().Where(target => target.ConstraintsList.Count > 0))
        {
            ValidateConstraints(target, whereClauses.OfType<GenericConstraintClauseWhereClauseNode>()
                .FirstOrDefault(clause => targets.TryGetValue(clause.Name.Lexeme, out var parameter) && ReferenceEquals(parameter, target)) ?? DeclarationOf(target));
        }
    }

    /// <summary>
    /// The adhoc refinement clauses after the first on each name, which register nothing: a declaration
    /// refines a name once (adhoc-refinement-constraints Requirement 4.6). <see cref="Resolve(ImmutableArray{WhereClauseNode}, IReadOnlyList{TypeParameter}, IReadOnlyList{Parameter}?, Scope)"/>
    /// refuses each one; <see cref="ResolveRenamed"/> skips them silently, as a clone reads its source's
    /// clauses and the source's own declaration is refused already.
    /// </summary>
    internal static IReadOnlySet<WhereClauseNode> RepeatedRefinements(ImmutableArray<WhereClauseNode> whereClauses)
    {
        var named = new HashSet<string>(StringComparer.Ordinal);
        var repeated = new HashSet<WhereClauseNode>(ReferenceEqualityComparer.Instance);

        foreach(var adhoc in whereClauses.OfType<AdhocRefinementConstraintWhereClauseNode>())
        {
            if(!named.Add(adhoc.Name.Lexeme))
            {
                _ = repeated.Add(adhoc);
            }
        }

        return repeated;
    }

    private void ResolveWhereConstraints(IReadOnlyList<(TypeParameter Target, ConstraintListNode List)> targets, Scope scope)
    {
        var pending = targets.GroupBy(entry => entry.Target).ToDictionary(group => group.Key,
            group => new PendingConstraints(this, group.Key, Constraining(group.Key, scope),
                [.. group.SelectMany(entry => EnumerateConstraints(entry.List))]));
        var previous = scopeResolver.ConstraintCompleter;
        scopeResolver.ConstraintCompleter = (parameter, found) =>
        {
            if(pending.TryGetValue(parameter, out var constraints))
            {
                constraints.CompleteUntil(found);
            }
            else
            {
                previous?.Invoke(parameter, found);
            }
        };

        try
        {
            foreach(var constraints in pending.Values)
            {
                constraints.CompleteUntil();
            }
        }
        finally
        {
            scopeResolver.ConstraintCompleter = previous;
        }
    }

    private static Scope Constraining(TypeParameter target, Scope scope)
    {
        return target.IsPack ? new PackConstraintScope(scope, target) : scope;
    }

    /// <summary>
    /// Resolves an adhoc refinement constraint (where x >= 0). On a dependent type parameter the
    /// predicate is stashed beside its domain; on a method parameter it BECOMES the parameter's type,
    /// an anonymous refinement of the declared one -- `Foo(int x) where x > 90` takes an unnamed
    /// `int > 90` -- so every reader of a parameter's type sees the constraint where a named
    /// refinement would sit, and nothing has to remember a second field.
    /// </summary>
    private void ResolveAdhocRefinement(
        AdhocRefinementConstraintWhereClauseNode adhoc,
        IReadOnlyList<TypeParameter> typeParameters,
        IReadOnlyList<Parameter>? parameters)
    {
        var name = adhoc.Name.Lexeme;

        var typeParam = FindTypeParameter(name, typeParameters);
        if(typeParam is not null)
        {
            typeParam.RefinementNode = adhoc.Predicate;
            return;
        }

        var param = FindParameter(name, parameters);
        if(param is not null)
        {
            param.Type = TypeInterner.CreateRefinedType(param.Type, adhoc.Predicate);
            return;
        }

        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.UnresolvedConstraintTarget, adhoc, null, new NameValue(name));
    }

    private static Parameter? FindParameter(string name, IReadOnlyList<Parameter>? parameters)
    {
        if(parameters is null)
        {
            return null;
        }

        for(var i = 0; i < parameters.Count; i++)
        {
            if(parameters[i].Name == name)
            {
                return parameters[i];
            }
        }

        return null;
    }

    /// <summary>
    /// Shared by type-parameter <c>where</c> clauses and by a type slot's own (<c>:</c>) bound.
    /// </summary>
    internal void ResolveConstraintList(ConstraintListNode constraintList, TypeParameter subject, Scope scope)
    {
        foreach(var constraint in EnumerateConstraints(constraintList))
        {
            subject.ConstraintsList.Add(BindConstraint(constraint, subject, scope));
        }
    }

    private static IEnumerable<ConstraintNode> EnumerateConstraints(ConstraintListNode list)
    {
        yield return list.Constraint;
        foreach(var constraint in list.Constraints)
        {
            yield return constraint;
        }
    }

    private TypeParameterConstraint BindConstraint(ConstraintNode constraint, TypeParameter subject, Scope scope)
    {
        return constraint switch
        {
            ClassConstraintConstraintNode => new KeywordConstraint(TypeParameterConstraintKind.Class),
            StructConstraintConstraintNode => new KeywordConstraint(TypeParameterConstraintKind.Struct),
            StampableConstraintConstraintNode => new KeywordConstraint(TypeParameterConstraintKind.Stampable),
            ReadonlyConstraintConstraintNode => new KeywordConstraint(TypeParameterConstraintKind.Readonly),
            MutableConstraintConstraintNode => new KeywordConstraint(TypeParameterConstraintKind.Mutable),
            OwnedConstraintConstraintNode => new KeywordConstraint(TypeParameterConstraintKind.Owned),
            LinearConstraintConstraintNode => new KeywordConstraint(TypeParameterConstraintKind.Linear),
            AffineConstraintConstraintNode => new KeywordConstraint(TypeParameterConstraintKind.Affine),
            RelevantConstraintConstraintNode => new KeywordConstraint(TypeParameterConstraintKind.Relevant),
            DefaultConstraintConstraintNode => new KeywordConstraint(TypeParameterConstraintKind.Default),
            ConstructorConstraintConstraintNode ctor => ResolveConstructorConstraint(ctor, scope),
            TypeConstraintConstraintNode type => ResolveTypeConstraint(type, subject, scope),
            _ => throw new InvalidOperationException($"Unrecognized constraint node: {constraint.GetType().Name}")
        };
    }

    private sealed class PendingConstraints(ConstraintResolver resolver, TypeParameter target, Scope scope, ConstraintNode[] nodes)
    {
        private int next;

        public void CompleteUntil(Func<bool>? found = null)
        {
            while(next < nodes.Length)
            {
                // Reentrant lookup can finish a later bound first. The backing list still follows the declaration order.
                var position = target.ConstraintsList.Count;
                var constraint = resolver.BindConstraint(nodes[next++], target, scope);
                target.ConstraintsList.Insert(position, constraint);
                if(found?.Invoke() == true)
                {
                    return;
                }
            }
        }
    }

    private ConstructorConstraint ResolveConstructorConstraint(
        ConstructorConstraintConstraintNode ctor, Scope scope)
    {
        if(ctor.ParamTypes is null)
        {
            return new ConstructorConstraint([]);
        }

        var paramTypes = new List<IMistType>
        {
            scopeResolver.Resolve(ctor.ParamTypes.TypeReference, scope)
        };

        foreach(var typeRef in ctor.ParamTypes.TypeReferences)
        {
            paramTypes.Add(scopeResolver.Resolve(typeRef, scope));
        }

        return new ConstructorConstraint(paramTypes);
    }

    private TypeConstraint ResolveTypeConstraint(TypeConstraintConstraintNode typeNode, TypeParameter subject, Scope scope)
    {
        if(typeNode.Type.SingleTypeRefs.Length == 0)
        {
            context.ProgramModel.ConstructorConstraintClosures.MarkSite(typeNode.Type.First, ClosingSite.ConstraintBound, subject);
        }

        var resolved = scopeResolver.Resolve(typeNode.Type, scope);
        return new TypeConstraint(resolved);
    }

    private static TypeParameter? FindTypeParameter(string name, IReadOnlyList<TypeParameter> typeParameters)
    {
        for(var i = 0; i < typeParameters.Count; i++)
        {
            if(typeParameters[i].Name == name)
            {
                return typeParameters[i];
            }
        }

        return null;
    }

    // ═══════════════════════════════════════════════════════════════════════
    // Validation
    // ═══════════════════════════════════════════════════════════════════════

    private void ValidateConstraints(TypeParameter typeParam, Storm.Runtime.SyntaxNode? declaration)
    {
        var seen = new HashSet<TypeParameterConstraintKind>();

        foreach(var constraint in typeParam.ConstraintsList)
        {
            // Only keyword constraints can be duplicated or conflict.
            if(constraint is not KeywordConstraint)
            {
                continue;
            }

            if(!seen.Add(constraint.Kind))
            {
                ReportConstraint(ProgramModelDiagnostics.DuplicateConstraint, declaration,
                    new NameValue(typeParam.Name), new EnumValue(GetConstraintKeyword(constraint.Kind)));
            }
        }

        CheckConflict(typeParam, declaration, seen, TypeParameterConstraintKind.Class, TypeParameterConstraintKind.Struct);
        CheckConflict(typeParam, declaration, seen, TypeParameterConstraintKind.Class, TypeParameterConstraintKind.Stampable);
        CheckConflict(typeParam, declaration, seen, TypeParameterConstraintKind.Readonly, TypeParameterConstraintKind.Mutable);
        CheckSubstructuralConflicts(typeParam, declaration, seen);
    }

    private void CheckConflict(
        TypeParameter typeParam,
        Storm.Runtime.SyntaxNode? declaration,
        HashSet<TypeParameterConstraintKind> seen,
        TypeParameterConstraintKind a,
        TypeParameterConstraintKind b)
    {
        if(seen.Contains(a) && seen.Contains(b))
        {
            ReportConstraint(ProgramModelDiagnostics.ConflictingConstraints, declaration,
                new NameValue(typeParam.Name), new EnumValue(GetConstraintKeyword(a)), new EnumValue(GetConstraintKeyword(b)));
        }
    }

    private void CheckSubstructuralConflicts(TypeParameter typeParam, Storm.Runtime.SyntaxNode? declaration, HashSet<TypeParameterConstraintKind> seen)
    {
        var hasLinear = seen.Contains(TypeParameterConstraintKind.Linear);
        var hasAffine = seen.Contains(TypeParameterConstraintKind.Affine);
        var hasRelevant = seen.Contains(TypeParameterConstraintKind.Relevant);

        if(hasLinear && hasAffine)
        {
            ReportConstraint(ProgramModelDiagnostics.ConflictingConstraints, declaration,
                new NameValue(typeParam.Name), new EnumValue("linear"), new EnumValue("affine"));
        }

        if(hasLinear && hasRelevant)
        {
            ReportConstraint(ProgramModelDiagnostics.ConflictingConstraints, declaration,
                new NameValue(typeParam.Name), new EnumValue("linear"), new EnumValue("relevant"));
        }

        if(hasAffine && hasRelevant)
        {
            ReportConstraint(ProgramModelDiagnostics.ConflictingConstraints, declaration,
                new NameValue(typeParam.Name), new EnumValue("affine"), new EnumValue("relevant"));
        }
    }

    private static Storm.Runtime.SyntaxNode? DeclarationOf(TypeParameter parameter)
    {
        return parameter.DeclaringMethod?.DeclarationNode ?? (parameter.DeclaringType switch
        {
            MemberType member => member.DeclarationNode,
            TypeAlias alias => alias.DeclarationNode,
            Newtype newtype => newtype.DeclarationNode,
            EnumType enumType => enumType.DeclarationNode,
            _ => null,
        });
    }

    private void ReportConstraint(MistDiagnostic descriptor, Storm.Runtime.SyntaxNode? declaration, params ReadOnlySpan<SlotValue> arguments)
    {
        if(declaration is not null)
        {
            context.Diagnostics.ReportAtNodeTyped(descriptor, declaration, null, arguments);
        }
        else
        {
            context.Diagnostics.ReportTyped(descriptor, new Absent(AbsenceReason.Unavailable), arguments);
        }
    }

    private static string GetConstraintKeyword(TypeParameterConstraintKind kind)
    {
        return kind switch
        {
            TypeParameterConstraintKind.Class => "class",
            TypeParameterConstraintKind.Struct => "struct",
            TypeParameterConstraintKind.Stampable => "stampable",
            TypeParameterConstraintKind.Readonly => "readonly",
            TypeParameterConstraintKind.Mutable => "mutable",
            TypeParameterConstraintKind.Owned => "owned",
            TypeParameterConstraintKind.Linear => "linear",
            TypeParameterConstraintKind.Affine => "affine",
            TypeParameterConstraintKind.Relevant => "relevant",
            TypeParameterConstraintKind.Constructor => "new()",
            TypeParameterConstraintKind.Default => "default",
            TypeParameterConstraintKind.Type => "type",
            _ => kind.ToString()
        };
    }
}