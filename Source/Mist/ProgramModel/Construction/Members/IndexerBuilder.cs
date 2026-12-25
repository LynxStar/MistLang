using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Members;

internal sealed class IndexerBuilder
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

        if(modifiers.IsAsync)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.AsyncOnlyOnMethods, indexerDecl, null);
        }

        if(modifiers.IsIntrinsic)
        {
            var typeIsIntrinsic = memberType is ConcreteType concrete && concrete.IsIntrinsic;
            IntrinsicMemberValidation.Validate(typeIsIntrinsic, memberType.Name, modifiers.Accessibility == Accessibility.Public, indexerDecl, context.Diagnostics);
        }

        var allowAutoAccessors = isAbstract || modifiers.IsIntrinsic;

        var site = new AccessorSite("indexer", modifiers, memberType, isAbstract);
        PropertyAccessor? getter = null;
        PropertyAccessor? setter = null;

        var accessors = indexerDecl.Body switch
        {
            BlockIndexerBodyIndexerBodyNode blockBody => blockBody.Accessors,
            _ => default,
        };

        if(!accessors.IsDefault)
        {
            foreach(var accessor in accessors)
            {
                getter = accessor switch
                {
                    AutoGetAccessorAccessorDeclarationNode autoGet => BuildAutoGet(autoGet, site, allowAutoAccessors),
                    BlockGetAccessorAccessorDeclarationNode blockGet => BuildBlockGet(blockGet, site),
                    ExpressionGetAccessorAccessorDeclarationNode exprGet => BuildExpressionGet(exprGet, site),
                    _ => getter,
                };

                setter = accessor switch
                {
                    AutoSetAccessorAccessorDeclarationNode autoSet => BuildAutoSet(autoSet, site, allowAutoAccessors),
                    BlockSetAccessorAccessorDeclarationNode blockSet => BuildBlockSet(blockSet, site),
                    ExpressionSetAccessorAccessorDeclarationNode exprSet => BuildExpressionSet(exprSet, site),
                    AutoInitAccessorAccessorDeclarationNode => RejectInitAccessor(indexerDecl),
                    BlockInitAccessorAccessorDeclarationNode => RejectInitAccessor(indexerDecl),
                    ExpressionInitAccessorAccessorDeclarationNode => RejectInitAccessor(indexerDecl),
                    _ => setter,
                };
            }
        }

        TypeParameter? readCondition = null;
        if(getter is not null && !modifiers.IsRef && memberType is ClassType { DisciplineSlot: { } slot } holder)
        {
            var result = OptionalUnion.InnerType(declared.Type) ?? declared.Type;
            if(ReferenceEquals(result is QualifiedType storage ? storage.ReferentType : result, slot))
            {
                if(holder.ProjectionMode == OwnershipKind.Owned && OwnedTypes.DeclaredDiscipline(slot) == SubstructuralDiscipline.None)
                {
                    readCondition = slot;
                }
                else if(OwnedTypes.ReadOf(result, holder.ProjectionClones) != StoredRead.CopyOrAlias)
                {
                    return;
                }
            }
        }

        var indexer = new Indexer(declared.Type, parameters, modifiers)
        {
            ReadCondition = readCondition,
            TypeIsFailed = declared.IsFailed,
            Scope = scope,
            DeclaringType = memberType,
            DeclarationNode = indexerDecl,
            Getter = getter,
            Setter = setter,
        };

        if(getter is null && setter is null)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.EmptyAccessorList, indexerDecl, null, new NameValue("indexer"));
        }

        context.Attributes.Build(indexerDecl.Attributes, indexer.DeclaredAttributesList, memberType.Scope);
        memberType.IndexersList.Add(indexer);
    }

    private PropertyAccessor BuildAutoGet(AutoGetAccessorAccessorDeclarationNode autoGet, AccessorSite site, bool allowAutoAccessors)
    {
        if(!allowAutoAccessors)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.IndexerCannotHaveAutoAccessor, autoGet, null);
        }

        return accessorBuilder.BuildGetter(autoGet.Promise, autoGet.AccessorModifier, site, autoGet, isAuto: true, body: null, expression: null);
    }

    private PropertyAccessor BuildAutoSet(AutoSetAccessorAccessorDeclarationNode autoSet, AccessorSite site, bool allowAutoAccessors)
    {
        if(!allowAutoAccessors)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.IndexerCannotHaveAutoAccessor, autoSet, null);
        }

        return accessorBuilder.BuildSetter(autoSet.Promise, autoSet.AccessorModifier, site, autoSet, isAuto: true, isInit: false, body: null, expression: null);
    }

    private PropertyAccessor BuildBlockGet(BlockGetAccessorAccessorDeclarationNode blockGet, AccessorSite site)
    {
        RefuseBodyOnIntrinsic(blockGet, site);

        return accessorBuilder.BuildGetter(blockGet.Promise, blockGet.AccessorModifier, site, blockGet, isAuto: false, body: blockGet.Body, expression: null);
    }

    private PropertyAccessor BuildExpressionGet(ExpressionGetAccessorAccessorDeclarationNode exprGet, AccessorSite site)
    {
        RefuseBodyOnIntrinsic(exprGet, site);

        return accessorBuilder.BuildGetter(exprGet.Promise, exprGet.AccessorModifier, site, exprGet, isAuto: false, body: null, expression: exprGet.Expression);
    }

    private PropertyAccessor BuildBlockSet(BlockSetAccessorAccessorDeclarationNode blockSet, AccessorSite site)
    {
        RefuseBodyOnIntrinsic(blockSet, site);

        return accessorBuilder.BuildSetter(blockSet.Promise, blockSet.AccessorModifier, site, blockSet, isAuto: false, isInit: false, body: blockSet.Body, expression: null);
    }

    private PropertyAccessor BuildExpressionSet(ExpressionSetAccessorAccessorDeclarationNode exprSet, AccessorSite site)
    {
        RefuseBodyOnIntrinsic(exprSet, site);

        return accessorBuilder.BuildSetter(exprSet.Promise, exprSet.AccessorModifier, site, exprSet, isAuto: false, isInit: false, body: null, expression: exprSet.Expression);
    }

    private void RefuseBodyOnIntrinsic(Storm.Runtime.SyntaxNode accessor, AccessorSite site)
    {
        if(site.Owner.IsIntrinsic)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.IntrinsicMemberCannotHaveBody, accessor, null, new NameValue("indexer"));
        }
    }

    private PropertyAccessor? RejectInitAccessor(Storm.Runtime.SyntaxNode locationNode)
    {
        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.IndexerCannotHaveInit, locationNode, null);
        return null;
    }
}