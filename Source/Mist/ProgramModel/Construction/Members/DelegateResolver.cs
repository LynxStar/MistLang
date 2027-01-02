using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramModel.Construction.Members;

/// <summary>
/// The one place every callable's modifiers, parameters and body are resolved and the
/// intrinsic-or-body contract is checked.
/// </summary>
internal sealed class DelegateResolver
{
    private readonly BuilderContext context;
    private readonly ParameterBuilder parameterBuilder;
    private readonly ScopeResolver scopeResolver;

    public DelegateResolver(BuilderContext context, ParameterBuilder parameterBuilder, ScopeResolver scopeResolver)
    {
        this.context = context;
        this.parameterBuilder = parameterBuilder;
        this.scopeResolver = scopeResolver;
    }

    public ResolvedDelegate ResolveDelegate<TNode>(TNode node, Scope scope, IMethodHost host, string memberName)
        where TNode : SyntaxNode, IDelegateNode
    {
        return Resolve(node, scope, host, memberName, new CallableSteps(context, scopeResolver, node, scope, host, memberName));
    }

    public ResolvedFullDelegate ResolveFullDelegate<TNode>(TNode node, Scope scope, IMethodHost host, string memberName)
        where TNode : SyntaxNode, IFullDelegateNode
    {
        var steps = new CallableSteps(context, scopeResolver, node, scope, host, memberName);
        var callable = Resolve(node, scope, host, memberName, steps);
        var thisTier = ReceiverClauses.Bind(
            node, node.WithClauses, callable.Modifiers, callable.Parameters, (IGenericDeclaration)host, steps, TypeReading.Instance);

        return new ResolvedFullDelegate(callable, steps.ContextBindings, thisTier);
    }

    private ResolvedDelegate Resolve<TNode>(TNode node, Scope scope, IMethodHost host, string memberName, CallableSteps steps)
        where TNode : SyntaxNode, IDelegateNode
    {
        var modifiers = ModifierBuilder.ForMember(node, context.Diagnostics, host);
        var parameters = parameterBuilder.Resolve(node.Parameters, scope);
        var block = CallableDeclaration.Bind(
            node.Body, modifiers.IsIntrinsic, parameters, (IGenericDeclaration)host, memberName, steps, TypeReading.Instance);

        return new ResolvedDelegate(modifiers, parameters, block is null ? null : new Block(block));
    }
}