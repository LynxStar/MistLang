using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed partial class ScopeResolver
{
    public IReadOnlyList<IMistType> ResolveTypeArguments(TypeArgumentListNode syntax, Scope scope, IMistType definition)
    {
        var nodes = ArgumentNodes(syntax);
        var parameters = (definition as IHasTypeParameters)?.TypeParametersList;
        var arguments = ResolveArguments(nodes, scope, parameters);

        if(parameters is null)
        {
            return arguments;
        }

        for(var i = 0; i < arguments.Count; i++)
        {
            if(arguments[i] is not SpreadType spread)
            {
                continue;
            }

            if(PackBinding.AcceptsSpread(parameters, arguments.Count, i))
            {
                continue;
            }

            var node = nodes[i] is TypeReferenceTypeArgumentTypeArgumentNode type ? type.Type.First : (Storm.Runtime.SyntaxNode)nodes[i];
            ReportResolutionFailure(ProgramModelDiagnostics.SpreadNonPackArgument, node, null, new NameValue(spread.Operand.Name), new NameValue(MistType.StripArity(definition.Name)));
            arguments[i] = ErrorType.Instance;
        }

        return arguments;
    }

    private static List<TypeArgumentNode> ArgumentNodes(TypeArgumentListNode syntax)
    {
        return [syntax.TypeArgument, .. syntax.TypeArguments];
    }

    private List<IMistType> ResolveArguments(List<TypeArgumentNode> nodes, Scope scope, IReadOnlyList<TypeParameter>? parameters)
    {
        var arguments = new List<IMistType>(nodes.Count);

        for(var i = 0; i < nodes.Count; i++)
        {
            var slot = parameters is null ? null : SlotAt(parameters, nodes.Count, i);

            if(slot is { IsDependent: true, IsPack: false } && SlotValue(nodes[i], slot, scope) is { } value)
            {
                arguments.Add(value);
                continue;
            }

            ResolveTypeArgument(nodes[i], scope, arguments);

            if(slot is not null && RefinementClosings.Argument(arguments[^1], slot, context.ProgramModel.TypeInterner) is { } refinement)
            {
                arguments[^1] = refinement;
            }
        }

        return arguments;
    }
}