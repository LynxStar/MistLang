using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramModel.Construction.Members;

internal class HostScopes : IHostScopes
{
    public static HostScopes Instance { get; } = new();

    protected HostScopes()
    {
    }

    public bool IsInStandard(IGenericDeclaration host)
    {
        for(var scope = ((IMethodHost)host).Scope; scope is not null; scope = scope.Parent)
        {
            if(scope is AssemblyScope assembly)
            {
                return assembly.Assembly.Kind == MistAssemblyKind.Standard;
            }
        }

        return false;
    }
}

internal sealed class CallableSteps(
    BuilderContext context, ScopeResolver scopeResolver, SyntaxNode node, Scope scope, IMethodHost host, string memberName)
    : HostScopes, ICallableSteps, IReceiverClauseSteps
{
    public List<ContextBinding> ContextBindings { get; } = [];

    public void Project(IParameter parameter)
    {
        var declared = (Parameter)parameter;
        declared.Type = DelegateShape.Projected(declared.Type, context.ProgramModel.TypeInterner);
    }

    public void Refuse(BodyRefusal refusal)
    {
        switch(refusal)
        {
            case BodyRefusal.IntrinsicOnAbstract:
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.IntrinsicNotValidOnMember, node, null, new TextValue("abstract members"));
                break;
            case BodyRefusal.BodyOnIntrinsic:
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.IntrinsicMemberCannotHaveBody, node, null, new NameValue(memberName));
                break;
            case BodyRefusal.IntrinsicOffIntrinsicType:
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.IntrinsicRequiresIntrinsicType, node, null, new NameValue(host.Name));
                break;
            case BodyRefusal.BodyMissing:
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.MethodMustHaveBody, node, null, new NameValue(memberName));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(refusal), refusal, null);
        }
    }

    public ParameterNode? DeclarationOf(IParameter parameter)
    {
        return ((Parameter)parameter).DeclarationNode;
    }

    public bool IsFlattened(IParameter parameter)
    {
        return ((Parameter)parameter).IsFlattened;
    }

    public bool IsOwned(IConcreteType definition)
    {
        return OwnedDeclarations.IsOwned(definition);
    }

    public void Retain(IParameter parameter, OwnershipKind mode)
    {
        ((Parameter)parameter).RetainedOwnership = mode;
    }

    public void BindContext(ContextWithClauseWithClauseNode clause)
    {
        ContextBindings.Add(new ContextBinding(scopeResolver.Resolve(clause.Type, scope), clause.Name.Lexeme) { Node = clause });
    }

    public void RefuseProjection(WithClauseNode clause)
    {
        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.InvalidDisciplineProjection, clause, null,
            new TextValue("capture must name a parameter of the projected slot on a synchronous instance method"));
    }

    public void RefuseCapture(WithClauseNode clause, string name)
    {
        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.InvalidReceiverCapture, clause, null, new NameValue(name));
    }

    public void RefuseTier(WithClauseNode clause, string remedy)
    {
        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.RefThisTier, clause, null, new TextValue(remedy));
    }

    public void Unrecognized(WithClauseNode clause)
    {
        throw new InvalidOperationException($"Unrecognized with clause node: {clause.GetType().Name}");
    }
}