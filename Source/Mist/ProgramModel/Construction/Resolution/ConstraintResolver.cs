using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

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
        if(whereClauses.IsDefaultOrEmpty)
        {
            return;
        }

        var repeated = RepeatedRefinements(whereClauses);
        var genericTargets = new HashSet<string>(StringComparer.Ordinal);

        foreach(var clause in whereClauses)
        {
            switch(clause)
            {
                case GenericConstraintClauseWhereClauseNode generic:
                    ResolveGenericConstraintClause(generic, typeParameters, scope, genericTargets);
                    break;

                case AdhocRefinementConstraintWhereClauseNode adhoc when repeated.Contains(adhoc):
                    context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.DuplicateRefinementConstraint, adhoc, null, new NameValue(adhoc.Name.Lexeme));
                    break;

                case AdhocRefinementConstraintWhereClauseNode adhoc:
                    ResolveAdhocRefinement(adhoc, typeParameters, parameters);
                    break;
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
        var genericTargets = new HashSet<string>(StringComparer.Ordinal);
        var recoveryClauses = new List<(GenericConstraintClauseWhereClauseNode Clause, TypeParameter Target)>();

        foreach(var clause in whereClauses)
        {
            switch(clause)
            {
                case GenericConstraintClauseWhereClauseNode generic when targets.TryGetValue(generic.Name.Lexeme, out var target):
                    if(genericTargets.Add(generic.Name.Lexeme))
                    {
                        AppendConstraints(generic.Constraints, target, Constraining(target, scope));
                    }
                    else
                    {
                        target.HasInvalidConstraints = true;
                        recoveryClauses.Add((generic, target));
                    }

                    break;

                case AdhocRefinementConstraintWhereClauseNode adhoc when !repeated.Contains(adhoc) && targets.TryGetValue(adhoc.Name.Lexeme, out var target) && target.IsDependent:
                    target.RefinementNode = adhoc.Predicate;
                    break;
            }
        }

        foreach(var target in targets.Values.Distinct().Where(target => target.ConstraintsList.Count > 0))
        {
            ValidateConstraints(target, whereClauses.OfType<GenericConstraintClauseWhereClauseNode>()
                .FirstOrDefault(clause => targets.TryGetValue(clause.Name.Lexeme, out var parameter) && ReferenceEquals(parameter, target)) ?? DeclarationOf(target));
        }

        foreach(var (clause, target) in recoveryClauses)
        {
            AppendConstraints(clause.Constraints, target, Constraining(target, scope));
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

    private void ResolveGenericConstraintClause(
        GenericConstraintClauseWhereClauseNode generic,
        IReadOnlyList<TypeParameter> typeParameters,
        Scope scope,
        HashSet<string> genericTargets)
    {
        var name = generic.Name.Lexeme;
        var target = FindTypeParameter(name, typeParameters);

        if(target is null)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.UnresolvedConstraintTarget, generic, null, new NameValue(name));
            return;
        }

        if(!genericTargets.Add(name))
        {
            ReportInvalidConstraint(target, ProgramModelDiagnostics.DuplicateGenericConstraintClause, generic, new NameValue(name));
        }

        // Binding can use every written bound while validation stays within each clause.
        var firstConstraint = target.ConstraintsList.Count;
        AppendConstraints(generic.Constraints, target, Constraining(target, scope));
        ValidateConstraints(target, generic, firstConstraint);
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
            if(typeParam.IsDependent)
            {
                typeParam.RefinementNode = adhoc.Predicate;
            }
            else
            {
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.RefinementOnPlainTypeParameter, adhoc, null, new NameValue(name));
            }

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

    internal void ResolveConstraintList(ConstraintListNode bound, TypeParameter slot, Scope scope)
    {
        AppendConstraints(bound, slot, scope);
        ValidateConstraints(slot, bound);
    }

    private void AppendConstraints(ConstraintListNode constraintList, TypeParameter subject, Scope scope)
    {
        ResolveConstraint(constraintList.Constraint, subject, scope);

        foreach(var constraint in constraintList.Constraints)
        {
            ResolveConstraint(constraint, subject, scope);
        }
    }

    private void ResolveConstraint(ConstraintNode constraint, TypeParameter subject, Scope scope)
    {
        TypeParameterConstraint resolved = constraint switch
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

        subject.ConstraintsList.Add(resolved);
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

    private void ValidateConstraints(TypeParameter typeParam, SyntaxNode? declaration, int firstConstraint = 0)
    {
        var keywords = new HashSet<TypeParameterConstraintKind>();
        var baseClasses = 0;
        var parameterless = false;

        var constraints = typeParam.ConstraintsList;
        for(var index = firstConstraint; index < constraints.Count; index++)
        {
            var constraint = constraints[index];
            if(constraint is KeywordConstraint && !keywords.Add(constraint.Kind))
            {
                ReportConstraint(ProgramModelDiagnostics.DuplicateConstraint, declaration,
                    new NameValue(typeParam.Name), new EnumValue(GetConstraintKeyword(constraint.Kind)));
                constraints.RemoveAt(index);
                index--;
                continue;
            }

            if(constraint is TypeConstraint typed)
            {
                var definition = typed.ConstraintType is ConstructedType constructed ? constructed.Definition : typed.ConstraintType;
                if(definition is ClassType)
                {
                    baseClasses++;
                }
                else if(definition is StructType or EnumType)
                {
                    ReportInvalidConstraint(typeParam, ProgramModelDiagnostics.ValueTypeConstraint, declaration,
                        DiagnosticSnapshot.Type(typed.ConstraintType));
                }
            }

            parameterless |= constraint is ConstructorConstraint { ParameterTypes.Count: 0 };
        }

        if(baseClasses > 1)
        {
            ReportInvalidConstraint(typeParam, ProgramModelDiagnostics.MultipleBaseClassConstraints, declaration, new NameValue(typeParam.Name));
        }

        if(keywords.Contains(TypeParameterConstraintKind.Struct))
        {
            if(baseClasses > 0)
            {
                ReportInvalidConstraint(typeParam, ProgramModelDiagnostics.BaseClassWithStructConstraint, declaration, new NameValue(typeParam.Name));
            }

            if(parameterless)
            {
                ReportConstraint(ProgramModelDiagnostics.RedundantStructConstructorConstraint, declaration, new NameValue(typeParam.Name));
            }
        }

        CheckConflict(typeParam, declaration, keywords, TypeParameterConstraintKind.Class, TypeParameterConstraintKind.Struct);
        CheckConflict(typeParam, declaration, keywords, TypeParameterConstraintKind.Class, TypeParameterConstraintKind.Stampable);
        CheckConflict(typeParam, declaration, keywords, TypeParameterConstraintKind.Readonly, TypeParameterConstraintKind.Mutable);
        CheckConflict(typeParam, declaration, keywords, TypeParameterConstraintKind.Linear, TypeParameterConstraintKind.Affine);
        CheckConflict(typeParam, declaration, keywords, TypeParameterConstraintKind.Linear, TypeParameterConstraintKind.Relevant);
        CheckConflict(typeParam, declaration, keywords, TypeParameterConstraintKind.Affine, TypeParameterConstraintKind.Relevant);
    }

    private void CheckConflict(
        TypeParameter typeParam,
        SyntaxNode? declaration,
        HashSet<TypeParameterConstraintKind> seen,
        TypeParameterConstraintKind a,
        TypeParameterConstraintKind b)
    {
        if(seen.Contains(a) && seen.Contains(b))
        {
            ReportInvalidConstraint(typeParam, ProgramModelDiagnostics.ConflictingConstraints, declaration,
                new NameValue(typeParam.Name), new EnumValue(GetConstraintKeyword(a)), new EnumValue(GetConstraintKeyword(b)));
        }
    }

    private void ReportInvalidConstraint(TypeParameter parameter, MistDiagnostic descriptor, SyntaxNode? declaration, params ReadOnlySpan<SlotValue> arguments)
    {
        parameter.HasInvalidConstraints = true;
        ReportConstraint(descriptor, declaration, arguments);
    }

    private static SyntaxNode? DeclarationOf(TypeParameter parameter)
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

    private void ReportConstraint(MistDiagnostic descriptor, SyntaxNode? declaration, params ReadOnlySpan<SlotValue> arguments)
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