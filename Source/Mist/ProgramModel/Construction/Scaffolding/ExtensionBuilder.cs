using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Scaffolding;

/// <summary>
/// Phase 2 builder for the extension blocks Phase 1 stashed.
/// </summary>
internal sealed class ExtensionBuilder
{
    private readonly BuilderContext context;
    private readonly ScopeResolver scopeResolver;
    private readonly MethodBuilder methodBuilder;
    private readonly PropertyBuilder propertyBuilder;
    private readonly ConstraintResolver constraintResolver;

    public ExtensionBuilder(BuilderContext context, ScopeResolver scopeResolver)
    {
        this.context = context;
        this.scopeResolver = scopeResolver;
        constraintResolver = new ConstraintResolver(context, scopeResolver);
        var parameterBuilder = new ParameterBuilder(scopeResolver, context.Attributes, context.Diagnostics);
        var delegateResolver = new DelegateResolver(context, parameterBuilder, scopeResolver);
        var accessorBuilder = new AccessorBuilder(context);
        methodBuilder = new MethodBuilder(context, scopeResolver, delegateResolver, constraintResolver);
        propertyBuilder = new PropertyBuilder(context, scopeResolver, accessorBuilder);
    }

    public void BuildAll()
    {
        ExtensionRegistration.BuildAll(context.PendingExtensions.Select(pending => new Site(this, pending)), PlatformPaths.Instance);
    }

    private sealed class Site(ExtensionBuilder builder, PendingExtension pending) : IExtensionBlockSite
    {
        private readonly BuilderContext context = builder.context;
        private readonly ExtensionScope scope = new(pending.DeclaringScope);
        private ExtensionBlock? block;
        private MistNamespace? owner;

        public ExtensionBlockDeclarationNode Declaration()
        {
            return pending.Ast;
        }

        public void Open(string receiverName)
        {
            block = new ExtensionBlock(receiverName, pending.NamespaceName, scope, pending.Ast) { Assembly = pending.Assembly };
        }

        public void DeclareParameters(TypeParameterListNode parameters)
        {
            TypeParameterPopulator.Populate(block!, scope, null, parameters, context.Diagnostics, context.Domains);
        }

        public IMistType ResolveReceiver()
        {
            return builder.scopeResolver.Resolve(pending.Ast.ReceiverType, scope);
        }

        public void BindReceiver(string receiverName, IMistType receiver)
        {
            block!.ResolvedReceiverType = receiver;

            // The receiver becomes nameable HERE, before members resolve, because a member signature may
            // already mention it. A local rather than a parameter: the emitted `this` parameter does not
            // exist until the carrier is written, and the scope chain answers locals.
            block.Receiver = new LocalVariable(receiverName, receiver) { IsReceiver = true };
        }

        public ICompilationUnit? Unit()
        {
            return pending.Unit;
        }

        public int UnitExtensions()
        {
            return pending.Unit!.Extensions.Count;
        }

        public void NameCarrier(string name)
        {
            block!.CarrierName = name;
        }

        public void AddToUnit()
        {
            pending.Unit!.Extensions.Add(block!);
        }

        public void Method(MethodDeclarationNode node)
        {
            builder.methodBuilder.Resolve(node, block!);
        }

        public void Property(PropertyDeclarationNode node)
        {
            builder.propertyBuilder.Resolve(node, block!);
        }

        public void Unrecognized(ExtensionMemberDeclarationNode member)
        {
            throw new InvalidOperationException($"Unrecognized extension member declaration node: {member.GetType().Name}");
        }

        public void OpenNamespace()
        {
            owner = context.ProgramModel.GetOrAddNamespace(pending.NamespaceName);
        }

        public bool HasReceiver(IMistType receiver)
        {
            return owner!.Extensions.ContainsKey(receiver);
        }

        public void AddReceiver(IMistType receiver)
        {
            owner!.Extensions[receiver] = [];
        }

        public void Register(IMistType receiver)
        {
            owner!.Extensions[receiver].Add(block!);
        }
    }
}