using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Members;

internal sealed class ConstructorBuilder
{
    private readonly BuilderContext context;
    private readonly DelegateResolver delegateResolver;
    private readonly ConstraintResolver constraintResolver;

    public ConstructorBuilder(BuilderContext context, DelegateResolver delegateResolver, ConstraintResolver constraintResolver)
    {
        this.context = context;
        this.delegateResolver = delegateResolver;
        this.constraintResolver = constraintResolver;
    }

    public void Resolve(ConstructorDeclarationNode ctorDecl, ConcreteType concreteType)
    {
        ConstructorDeclaration.Declare(ctorDecl, new Steps(this, ctorDecl, concreteType));
    }

    private sealed class Steps(ConstructorBuilder builder, ConstructorDeclarationNode node, ConcreteType owner) : IConstructorSteps
    {
        // A constructor needs a member scope of its own for the same reason a method does: it
        // is the parent of the body scope, so without it the body chains to nothing and no
        // bare name in a constructor can reach the declaring type.
        private readonly MethodScope scope = new(owner.Scope);
        private ResolvedFullDelegate signature;
        private Constructor? constructor;

        public ThisTier? DeclaredThisTier => signature.DeclaredThisTier;

        public MemberModifiers ResolveSignature()
        {
            signature = builder.delegateResolver.ResolveFullDelegate(node, scope, owner, owner.Name);
            return signature.Modifiers;
        }

        public void SetStatic(bool isStatic)
        {
            scope.IsStatic = isStatic;
        }

        public void ResolveConstraints()
        {
            builder.constraintResolver.Resolve(node.Constraints, [], signature.Parameters, scope);
        }

        public void Refuse(ConstructorRefusal refusal)
        {
            var descriptor = refusal == ConstructorRefusal.Async
                ? ProgramModelDiagnostics.AsyncOnlyOnMethods
                : ProgramModelDiagnostics.ThisTierOnConstructor;
            builder.context.Diagnostics.ReportAtNodeTyped(descriptor, node, null);
        }

        public void Create(WrittenChain chain)
        {
            constructor = new Constructor(owner.Name, owner, signature.Parameters, signature.Modifiers)
            {
                DeclaringType = owner,
                DeclarationNode = node,
                Body = signature.Body,
                Scope = scope,
                ChainKind = chain.Kind,
                ChainNode = chain.Node,
            };
            constructor.ContextBindingsList.AddRange(signature.ContextBindings);
        }

        public void BuildAttributes()
        {
            builder.context.Attributes.Build(node.Attributes, constructor!.DeclaredAttributesList, owner.Scope);
        }

        public void Publish()
        {
            owner.ConstructorsList.Add(constructor!);
        }
    }
}