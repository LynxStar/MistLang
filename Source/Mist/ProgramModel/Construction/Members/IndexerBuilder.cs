using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Members;

internal sealed class IndexerBuilder : IIndexerFacts
{
    private readonly BuilderContext context;
    private readonly ScopeResolver scopeResolver;
    private readonly AccessorBuilder accessorBuilder;
    private readonly ParameterBuilder parameterBuilder;
    private readonly ConstraintResolver constraintResolver;

    public IndexerBuilder(
        BuilderContext context, ScopeResolver scopeResolver, AccessorBuilder accessorBuilder, ParameterBuilder parameterBuilder,
        ConstraintResolver constraintResolver)
    {
        this.context = context;
        this.scopeResolver = scopeResolver;
        this.accessorBuilder = accessorBuilder;
        this.parameterBuilder = parameterBuilder;
        this.constraintResolver = constraintResolver;
    }

    public void Resolve(IndexerDeclarationNode indexerDecl, MemberType memberType)
    {
        var scope = new MemberScope(memberType.Scope);
        var declared = scopeResolver.ResolveWithFailure(indexerDecl.Type, scope);
        var modifiers = ModifierBuilder.ForMember(indexerDecl, context.Diagnostics, memberType);
        var parameters = parameterBuilder.Resolve(indexerDecl.Parameters, scope);
        constraintResolver.Resolve(indexerDecl.Constraints, [], parameters, scope);
        var isAbstract = memberType is AbstractType;

        StorageTypeValidation.Validate(declared.Type, $"Indexer '{memberType.Name}.this[]'", indexerDecl, context);

        var plan = new IndexerPlan(modifiers, isAbstract);
        if(plan.RefuseAsync)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.AsyncOnlyOnMethods, indexerDecl, null);
        }

        if(plan.ValidateIntrinsic)
        {
            var typeIsIntrinsic = memberType is ConcreteType concrete && concrete.IsIntrinsic;
            IntrinsicMemberValidation.Validate(typeIsIntrinsic, memberType.Name, modifiers.Accessibility == Accessibility.Public, indexerDecl, context.Diagnostics);
        }

        var site = new AccessorSite("indexer", modifiers, memberType, isAbstract);
        PropertyAccessor? getter = null;
        PropertyAccessor? setter = null;
        if(IndexerPlan.Block(indexerDecl) is { } block)
        {
            foreach(var node in block.Accessors)
            {
                var shape = AccessorShape.Read(node);
                var step = plan.Decide(shape);
                switch(step.Refusal)
                {
                    case IndexerRefusal.Auto:
                        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.IndexerCannotHaveAutoAccessor, node, null);
                        break;
                    case IndexerRefusal.Body:
                        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.IntrinsicMemberCannotHaveBody, node, null, new NameValue("indexer"));
                        break;
                }

                switch(step.Action)
                {
                    case IndexerAction.BuildGetter:
                        getter = accessorBuilder.BuildGetter(shape.Promise, shape.Modifier, site, node, shape.IsAuto, shape.Body, shape.Expression);
                        break;
                    case IndexerAction.BuildSetter:
                        setter = accessorBuilder.BuildSetter(shape.Promise, shape.Modifier, site, node, shape.IsAuto, false, shape.Body, shape.Expression);
                        break;
                    case IndexerAction.RejectInitAndClearSetter:
                        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.IndexerCannotHaveInit, indexerDecl, null);
                        setter = null;
                        break;
                }
            }
        }

        var publication = IndexerReads.Publish(getter is not null, modifiers.IsRef, memberType, declared.Type, this);
        if(!publication.Include)
        {
            return;
        }

        var indexer = new Indexer(declared.Type, parameters, modifiers)
        {
            ReadCondition = (TypeParameter?)publication.ReadCondition,
            TypeIsFailed = declared.IsFailed,
            Scope = scope,
            DeclaringType = memberType,
            DeclarationNode = indexerDecl,
            Getter = getter,
            Setter = setter,
        };

        if(IndexerPlan.Empty(getter is not null, setter is not null))
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.EmptyAccessorList, indexerDecl, null, new NameValue("indexer"));
        }

        context.Attributes.Build(indexerDecl.Attributes, indexer.DeclaredAttributesList, memberType.Scope);
        memberType.IndexersList.Add(indexer);
    }

    ITypeParameter? IIndexerFacts.Slot(IMistType host)
    {
        return (host as ClassType)?.DisciplineSlot;
    }

    IMistType IIndexerFacts.Storage(IMistType declared)
    {
        return OptionalUnion.InnerType(declared) ?? declared;
    }

    OwnershipKind IIndexerFacts.Mode(IMistType host)
    {
        return ((ClassType)host).ProjectionMode;
    }

    bool IIndexerFacts.HasNoDiscipline(ITypeParameter slot)
    {
        return OwnedTypes.DeclaredDiscipline((TypeParameter)slot) == SubstructuralDiscipline.None;
    }

    bool IIndexerFacts.CanCopyOrAlias(IMistType host, IMistType storage)
    {
        return OwnedTypes.ReadOf(storage, ((ClassType)host).ProjectionClones) == StoredRead.CopyOrAlias;
    }
}