using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Types;

internal sealed class TypeAliasBuilder(BuilderContext context, ScopeResolver scopeResolver)
{
    private readonly TypeAliasConstruction construction = new(new AliasEntities(context, scopeResolver));

    /// <summary>
    /// Re-entrant: an alias whose target names a later-declared alias is completed on demand from
    /// <see cref="ScopeResolver.ExpandAlias(TypeAlias, IReadOnlyList{IMistType}?, Storm.Runtime.SyntaxNode?)"/>, so a
    /// second call for an already-built alias returns without work, and re-entering an alias
    /// still being built is the definition of a cycle -- reported at that alias's declaration,
    /// which resolves to an error type to stop the recursion.
    /// </summary>
    public void Build(TypeAlias typeDef)
    {
        if(!construction.Begin(typeDef))
        {
            return;
        }

        try
        {
            construction.Build(typeDef);
        }
        finally
        {
            construction.End(typeDef);
        }
    }

    private sealed class AliasEntities(BuilderContext context, ScopeResolver scopeResolver) : ITypeAliasEntities
    {
        public TypeAliasDeclarationNode Declaration(ITypeAlias alias)
        {
            return ((TypeAlias)alias).DeclarationNode;
        }

        public IMistType FailureType()
        {
            return ErrorType.Instance;
        }

        public void ReportCycle(ITypeAlias alias)
        {
            context.Diagnostics.ReportAtNodeTyped(
                ProgramModelDiagnostics.CyclicTypeAlias, Declaration(alias), null, new NameValue(MistType.StripArity(alias.Name)));
        }

        public void Complete(ITypeAlias alias, IMistType target)
        {
            ((TypeAlias)alias).AliasedType = target;
        }

        public void MarkFailed(ITypeAlias alias)
        {
            ((TypeAlias)alias).IsFailed = true;
        }

        public void ResolveModifiers(ITypeAlias alias)
        {
            var declared = (TypeAlias)alias;
            declared.Modifiers = ModifierBuilder.Build(declared.DeclarationNode, context.Diagnostics, declared.DeclaringType);
        }

        public void ResolveConstraints(ITypeAlias alias)
        {
            var declared = (TypeAlias)alias;
            new ConstraintResolver(context, scopeResolver).Resolve(
                declared.DeclarationNode.Constraints, declared.TypeParametersList, declared.Scope);
        }

        public IMistType BindTarget(ITypeAlias alias, SingleTypeRefNode? target, Func<IMistType> resolve)
        {
            var declared = (TypeAlias)alias;
            return context.ProgramModel.ConstructorConstraintClosures.BindSubstitutionTarget(declared, declared.Scope, target, resolve);
        }

        public TypeResolution Resolve(ITypeAlias alias, SingleTypeRefNode written)
        {
            return scopeResolver.ResolveWithFailure(written, ((TypeAlias)alias).Scope);
        }

        public IMistType Refine(ITypeAlias alias, IMistType baseType, RefinementPredicateNode refinement)
        {
            return TypeInterner.CreateRefinedType(
                baseType, refinement, alias.Name, PredicateParameters.Of(refinement, (TypeAlias)alias));
        }

        public IMistType Unite(ITypeAlias alias, IReadOnlyList<IMistType> constituents, RefinableTypeExpressionNode written)
        {
            context.ProgramModel.CompositeApplications.Record(CompositeKind.Union, constituents, written, ((TypeAlias)alias).Scope);
            return context.ProgramModel.TypeInterner.GetOrCreateUnionType(constituents);
        }
    }
}