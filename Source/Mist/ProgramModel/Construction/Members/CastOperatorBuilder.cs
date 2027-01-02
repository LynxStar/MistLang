using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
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
        OperatorDeclarations.ConstructCast(castOpDecl, new Steps(this, castOpDecl, typeDef));
    }

    private sealed class Steps(CastOperatorBuilder builder, CastOperatorDeclarationNode node, ConcreteType host) : ICastOperatorSteps
    {
        private readonly BuilderContext context = builder.context;
        private readonly MethodScope scope = new(host.Scope);
        private ResolvedDelegate common;
        private TypeResolution target;
        private CastOperator created = null!;

        public OperatorSignature ResolveSignature()
        {
            common = builder.delegateResolver.ResolveDelegate(node, scope, host, "cast operator");
            scope.IsStatic = common.Modifiers.IsStatic;
            return new OperatorSignature(common.Modifiers, common.Parameters);
        }

        public void ResolveTarget()
        {
            target = builder.scopeResolver.ResolveWithFailure(node.TargetType, scope);
        }

        public void Refuse(OperatorRefusal refusal)
        {
            OperatorRefusals.Report(refusal, node, context.Diagnostics);
        }

        public void Create(IParameter source, bool isImplicit)
        {
            created = new CastOperator(target.Type, (Parameter)source, isImplicit, common.Modifiers)
            {
                ReturnTypeIsFailed = target.IsFailed,
                Body = common.Body,
                Scope = scope,
                DeclaringType = host,
                DeclarationNode = node,
            };
        }

        public void BuildAttributes()
        {
            context.Attributes.Build(node.Attributes, created.DeclaredAttributesList, host.Scope);
        }

        public void Register()
        {
            host.CastOperatorsList.Add(created);
        }
    }
}