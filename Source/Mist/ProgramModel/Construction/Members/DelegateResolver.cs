using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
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
        var modifiers = ModifierBuilder.ForMember(node, context.Diagnostics, host);

        var parameters = parameterBuilder.Resolve(node.Parameters, scope);
        if(modifiers.IsIntrinsic)
        {
            parameters.ForEach(parameter => parameter.Type = DelegateShape.Projected(parameter.Type, context.ProgramModel.TypeInterner));
        }

        var body = ResolveBody(node.Body);

        ValidateIntrinsicOrBody(node, host, memberName, modifiers, body);

        return new ResolvedDelegate(modifiers, parameters, body);
    }

    public ResolvedFullDelegate ResolveFullDelegate<TNode>(TNode node, Scope scope, IMethodHost host, string memberName)
        where TNode : SyntaxNode, IFullDelegateNode
    {
        var baseDelegate = ResolveDelegate(node, scope, host, memberName);
        var (contextBindings, thisTier) = ResolveWithClauses(node.WithClauses, scope, host, baseDelegate, node is MethodDeclarationNode or ConstructorDeclarationNode);

        return new ResolvedFullDelegate(baseDelegate, contextBindings, thisTier);
    }

    private (List<ContextBinding> contextBindings, ThisTier? thisTier) ResolveWithClauses(
        ImmutableArray<WithClauseNode> withClauses,
        Scope scope,
        IMethodHost host,
        ResolvedDelegate callable,
        bool method)
    {
        var contextBindings = new List<ContextBinding>();
        ThisTier? thisTier = null;

        if(withClauses.IsDefaultOrEmpty)
        {
            return (contextBindings, thisTier);
        }

        foreach(var clause in withClauses)
        {
            switch(clause)
            {
                case ProjectedCaptureClauseWithClauseNode projected:
                    var input = callable.Parameters.Find(p => p.Name == projected.Parameter.Lexeme);
                    if(method && !callable.Modifiers.IsStatic && !callable.Modifiers.IsAsync && host is ClassType
                        && input is { Type: TypeParameter slot, IsRetainedByReceiver: false, IsFlattened: false, DeclarationNode: { OwnershipSpecifier: null, RefModifier: null, Modifier: null } }
                        && ReferenceEquals(slot.DeclaringType, host) && slot.ProjectedOwnership is not null
                        && withClauses.OfType<ProjectedCaptureClauseWithClauseNode>().Count(clause => clause.Parameter.Lexeme == input.Name) == 1)
                    {
                        input.RetainedOwnership = slot.ProjectedOwnership.Value;
                    }
                    else
                    {
                        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.InvalidDisciplineProjection, projected, null,
                            new TextValue("capture must name a parameter of the projected slot on a synchronous instance method"));
                    }

                    break;

                case LiveCaptureClauseWithClauseNode live:
                    captureParameter(live.Parameter.Lexeme, OwnershipKind.ReadonlyRef, live);
                    break;
                case ReceiverCaptureClauseWithClauseNode capture:
                    captureParameter(capture.Parameter.Lexeme, capture.CaptureKind.Lexeme switch
                    {
                        "borrow" => OwnershipKind.Borrowed,
                        "frozen" => OwnershipKind.Frozen,
                        _ => OwnershipKind.Unrestricted,
                    }, capture);
                    break;

                case ThisTierWithClauseWithClauseNode tierClause:
                    thisTier = MapOwnershipSpecifierToThisTier(tierClause.Tier);
                    if(thisTier is null)
                    {
                        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.RefThisTier, tierClause, null, new TextValue(RefThisTierRemedy(host)));
                    }

                    break;

                case ContextWithClauseWithClauseNode contextClause:
                    var resolvedType = scopeResolver.Resolve(contextClause.Type, scope);
                    contextBindings.Add(new ContextBinding(resolvedType, contextClause.Name.Lexeme) { Node = contextClause });
                    break;

                default:
                    throw new InvalidOperationException($"Unrecognized with clause node: {clause.GetType().Name}");
            }
        }

        return (contextBindings, thisTier);

        void captureParameter(string name, OwnershipKind mode, WithClauseNode clause)
        {
            var parameter = callable.Parameters.Find(p => p.Name == name);
            if(method && !callable.Modifiers.IsStatic && !callable.Modifiers.IsAsync && host is MemberType
                && parameter is { IsRetainedByReceiver: false, IsFlattened: false }
                && parameter.Modifier switch
                {
                    { IsRef: true, IsReadonly: true, Ownership: OwnershipKind.Unrestricted } => mode == OwnershipKind.ReadonlyRef,
                    { IsRef: false, Ownership: OwnershipKind.Frozen } => mode is OwnershipKind.Frozen or OwnershipKind.ReadonlyRef,
                    { IsRef: false, Ownership: OwnershipKind.Borrowed } => mode is OwnershipKind.Borrowed or OwnershipKind.Frozen or OwnershipKind.ReadonlyRef,
                    _ => false,
                })
            {
                parameter.RetainedOwnership = mode;
            }
            else
            {
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.InvalidReceiverCapture, clause, null, new NameValue(name));
            }
        }
    }

    internal static string RefThisTierRemedy(IMethodHost host)
    {
        var receiver = host is ExtensionBlock block ? block.ResolvedReceiverType : host as IMistType;

        return ((receiver as ConstructedType)?.Definition ?? receiver) is ConcreteType concrete && OwnedDeclarations.IsOwned(concrete)
            ? "write 'with owned', 'with borrowed', 'with frozen' or 'with readonly ref', or remove the clause"
            : "on a type that is not owned remove the clause, or write 'with readonly ref' for a member that only reads 'this'";
    }

    private static ThisTier? MapOwnershipSpecifierToThisTier(OwnershipSpecifierNode specifier)
    {
        return specifier switch
        {
            OwnedSpecifierOwnershipSpecifierNode => ThisTier.Owned,
            BorrowedSpecifierOwnershipSpecifierNode => ThisTier.Borrowed,
            FrozenSpecifierOwnershipSpecifierNode => ThisTier.Frozen,
            ReadonlyRefSpecifierOwnershipSpecifierNode => ThisTier.ReadonlyRef,
            _ => null,
        };
    }

    private static Block? ResolveBody(CallableBodyNode bodyNode)
    {
        if(bodyNode is CallableBlockBodyCallableBodyNode blockBody)
        {
            return new Block(blockBody.Block);
        }

        return null;
    }

    private void ValidateIntrinsicOrBody(
        SyntaxNode locationNode,
        IMethodHost host,
        string memberName,
        MemberModifiers modifiers,
        Block? body)
    {
        if(modifiers.IsIntrinsic)
        {
            ValidateIntrinsic(locationNode, host, memberName, body);
        }
        else
        {
            ValidateBodyRequired(locationNode, host, memberName, body);
        }
    }

    private void ValidateIntrinsic(
        SyntaxNode locationNode,
        IMethodHost host,
        string memberName,
        Block? body)
    {
        if(host.IsAbstract)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.IntrinsicNotValidOnMember, locationNode, null, new TextValue("abstract members"));
            return;
        }

        if(IntrinsicMemberValidation.AdmitsBody(host))
        {
            return;
        }

        if(body is not null)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.IntrinsicMemberCannotHaveBody, locationNode, null, new NameValue(memberName));
        }

        if(!host.IsIntrinsic && !ClrCatch.Declares(host, memberName))
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.IntrinsicRequiresIntrinsicType, locationNode, null, new NameValue(host.Name));
        }
    }

    private void ValidateBodyRequired(
        SyntaxNode locationNode,
        IMethodHost host,
        string memberName,
        Block? body)
    {
        if(body is null && !host.IsAbstract)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.MethodMustHaveBody, locationNode, null, new NameValue(memberName));
        }
    }
}