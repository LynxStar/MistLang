using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Members;

internal sealed class CastOperatorBuilder
{
    private readonly BuilderContext context;
    private readonly ScopeResolver scopeResolver;
    private readonly DelegateResolver delegateResolver;

    public CastOperatorBuilder(BuilderContext context, ScopeResolver scopeResolver, DelegateResolver delegateResolver)
    {
        this.context = context;
        this.scopeResolver = scopeResolver;
        this.delegateResolver = delegateResolver;
    }

    public void Resolve(CastOperatorDeclarationNode castOpDecl, ConcreteType typeDef)
    {
        var castScope = new MethodScope(typeDef.Scope);

        var common = delegateResolver.ResolveDelegate(castOpDecl, castScope, typeDef, "cast operator");
        castScope.IsStatic = common.Modifiers.IsStatic;

        var isImplicit = castOpDecl.CastKind is ImplicitCastCastOperatorKindNode;
        var targetType = scopeResolver.ResolveWithFailure(castOpDecl.TargetType, castScope);

        if(!common.Modifiers.IsStatic)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.OperatorMustBeStatic, castOpDecl, null);
        }

        if(common.Modifiers.IsAsync)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.AsyncOnlyOnMethods, castOpDecl, null);
        }

        if(common.Parameters.Count == 0)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.CastOperatorMissingParameter, castOpDecl, null);
            return;
        }

        var sourceParameter = common.Parameters[0];

        if(common.Parameters.Count > 1)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.CastOperatorTooManyParameters, castOpDecl, null);
        }

        var castOperator = new CastOperator(targetType.Type, sourceParameter, isImplicit, common.Modifiers)
        {
            ReturnTypeIsFailed = targetType.IsFailed,
            Body = common.Body,
            Scope = castScope,
            DeclaringType = typeDef,
            DeclarationNode = castOpDecl,
        };
        context.Attributes.Build(castOpDecl.Attributes, castOperator.DeclaredAttributesList, typeDef.Scope);
        typeDef.CastOperatorsList.Add(castOperator);
    }
}