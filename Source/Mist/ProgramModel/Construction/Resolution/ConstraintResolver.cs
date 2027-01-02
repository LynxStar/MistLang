using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts;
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
        ResolveGeneric(whereClauses, typeParameters, scope);
        ResolveRefinements(whereClauses, typeParameters, parameters);
    }

    internal void ResolveGeneric(
        ImmutableArray<WhereClauseNode> whereClauses, IReadOnlyList<TypeParameter> typeParameters, Scope scope)
    {
        if(!whereClauses.IsDefaultOrEmpty)
        {
            ConstraintClauses.Generic(whereClauses, typeParameters, new Site(this, scope));
        }
    }

    internal void ResolveRefinements(
        ImmutableArray<WhereClauseNode> whereClauses, IReadOnlyList<TypeParameter> typeParameters, IReadOnlyList<Parameter>? parameters, bool allowsStorage = false)
    {
        if(!whereClauses.IsDefaultOrEmpty)
        {
            ConstraintClauses.Refinements(whereClauses, typeParameters, parameters, allowsStorage,
                new HashSet<WhereClauseNode>(ReferenceEqualityComparer.Instance), new Site(this, null));
        }
    }

    public void ResolveRenamed(ImmutableArray<WhereClauseNode> whereClauses, IReadOnlyDictionary<string, TypeParameter> targets, Scope scope)
    {
        if(!whereClauses.IsDefaultOrEmpty)
        {
            ConstraintClauses.Renamed(whereClauses, new HashSet<WhereClauseNode>(ReferenceEqualityComparer.Instance), new Site(this, scope, targets));
        }
    }

    internal static IReadOnlySet<WhereClauseNode> RepeatedRefinements(ImmutableArray<WhereClauseNode> whereClauses)
    {
        var repeated = new HashSet<WhereClauseNode>(ReferenceEqualityComparer.Instance);
        if(!whereClauses.IsDefaultOrEmpty)
        {
            ConstraintClauses.Repeated(whereClauses, repeated);
        }

        return repeated;
    }

    internal void ResolveConstraintList(ConstraintListNode constraintList, TypeParameter subject, Scope scope)
    {
        ConstraintBatch.Direct(constraintList, subject, new Site(this, scope));
    }

    private sealed class Site(ConstraintResolver resolver, Scope? scope, IReadOnlyDictionary<string, TypeParameter>? targets = null) : IConstraintSite
    {
        public IEqualityComparer<ITypeParameter> Identity => ReferenceEqualityComparer.Instance;

        public bool IsDependent(ITypeParameter target)
        {
            return ((TypeParameter)target).IsDependent;
        }

        public void Attach(ITypeParameter target, AdhocRefinementConstraintWhereClauseNode clause)
        {
            ((TypeParameter)target).RefinementNode = clause.Predicate;
        }

        public void Refine(IParameter value, AdhocRefinementConstraintWhereClauseNode clause)
        {
            ((Parameter)value).Type = TypeInterner.CreateRefinedType(value.Type, clause.Predicate);
        }

        public void InvalidStorage(EmptyStorageClauseWhereClauseNode clause)
        {
            resolver.ReportConstraint(ProgramModelDiagnostics.InvalidStorageCondition, clause);
        }

        public void Unknown(WhereClauseNode clause, string name)
        {
            resolver.ReportConstraint(ProgramModelDiagnostics.UnresolvedConstraintTarget, clause, new NameValue(name));
        }

        public void Plain(AdhocRefinementConstraintWhereClauseNode clause)
        {
            resolver.ReportConstraint(ProgramModelDiagnostics.RefinementOnPlainTypeParameter, clause, new NameValue(clause.Name.Lexeme));
        }

        public void DuplicatePredicate(AdhocRefinementConstraintWhereClauseNode clause)
        {
            resolver.ReportConstraint(ProgramModelDiagnostics.DuplicateRefinementConstraint, clause, new NameValue(clause.Name.Lexeme));
        }

        public void DuplicateClause(GenericConstraintClauseWhereClauseNode clause)
        {
            resolver.ReportConstraint(ProgramModelDiagnostics.DuplicateGenericConstraintClause, clause, new NameValue(clause.Name.Lexeme));
        }

        public ITypeParameter? RenamedTarget(string name)
        {
            return targets!.GetValueOrDefault(name);
        }

        public IEnumerable<ITypeParameter> Targets()
        {
            return targets!.Values;
        }

        public SyntaxNode? Declaration(ITypeParameter target)
        {
            return DeclarationOf((TypeParameter)target);
        }

        public void Invalidate(ITypeParameter target)
        {
            ((TypeParameter)target).HasInvalidConstraints = true;
        }

        public bool IsPack(ITypeParameter target)
        {
            return ((TypeParameter)target).IsPack;
        }

        public IConstraintBinder PackScope(ITypeParameter target)
        {
            return new Site(resolver, new PackConstraintScope(scope!, (TypeParameter)target));
        }

        public void Run(ConstraintBatch batch)
        {
            var scopes = resolver.scopeResolver;
            var previous = scopes.ConstraintCompleter;
            scopes.ConstraintCompleter = (parameter, found) =>
            {
                if(!batch.Complete(parameter, found))
                {
                    previous?.Invoke(parameter, found);
                }
            };

            try
            {
                batch.Finish();
            }
            finally
            {
                scopes.ConstraintCompleter = previous;
            }
        }

        public ITypeParameterConstraint Bind(ConstraintNode node, ITypeParameter target, TypeParameterConstraintKind? kind)
        {
            return kind switch
            {
                TypeParameterConstraintKind.Constructor => resolver.ResolveConstructorConstraint((ConstructorConstraintConstraintNode)node, scope!),
                TypeParameterConstraintKind.Type => resolver.ResolveTypeConstraint((TypeConstraintConstraintNode)node, (TypeParameter)target, scope!),
                { } keyword => new KeywordConstraint(keyword),
                _ => throw new InvalidOperationException($"Unrecognized constraint node: {node.GetType().Name}")
            };
        }

        public void Append(ITypeParameter target, ITypeParameterConstraint bound)
        {
            ((TypeParameter)target).ConstraintsList.Add((TypeParameterConstraint)bound);
        }

        public void Insert(ITypeParameter target, int position, ITypeParameterConstraint bound)
        {
            ((TypeParameter)target).ConstraintsList.Insert(position, (TypeParameterConstraint)bound);
        }

        public void Remove(ITypeParameter target, int position)
        {
            ((TypeParameter)target).ConstraintsList.RemoveAt(position);
        }

        public void DuplicateKeyword(ITypeParameter target, SyntaxNode? anchor, TypeParameterConstraintKind kind)
        {
            resolver.ReportConstraint(ProgramModelDiagnostics.DuplicateConstraint, anchor,
                new NameValue(target.Name), new EnumValue(GetConstraintKeyword(kind)));
        }

        public void ValueBound(IMistType entity, SyntaxNode? anchor)
        {
            resolver.ReportConstraint(ProgramModelDiagnostics.ValueTypeConstraint, anchor, DiagnosticSnapshot.Type(entity));
        }

        public void MultipleBases(ITypeParameter target, SyntaxNode? anchor)
        {
            resolver.ReportConstraint(ProgramModelDiagnostics.MultipleBaseClassConstraints, anchor, new NameValue(target.Name));
        }

        public void StructBase(ITypeParameter target, SyntaxNode? anchor)
        {
            resolver.ReportConstraint(ProgramModelDiagnostics.BaseClassWithStructConstraint, anchor, new NameValue(target.Name));
        }

        public void RedundantConstructor(ITypeParameter target, SyntaxNode? anchor)
        {
            resolver.ReportConstraint(ProgramModelDiagnostics.RedundantStructConstructorConstraint, anchor, new NameValue(target.Name));
        }

        public void Conflict(ITypeParameter target, SyntaxNode? anchor, TypeParameterConstraintKind left, TypeParameterConstraintKind right)
        {
            resolver.ReportConstraint(ProgramModelDiagnostics.ConflictingConstraints, anchor,
                new NameValue(target.Name), new EnumValue(GetConstraintKeyword(left)), new EnumValue(GetConstraintKeyword(right)));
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