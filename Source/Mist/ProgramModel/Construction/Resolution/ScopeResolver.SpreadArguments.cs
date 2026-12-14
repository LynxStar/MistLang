using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed partial class ScopeResolver
{
    public IReadOnlyList<IMistType> ResolveTypeArguments(TypeArgumentListNode syntax, Scope scope, IMistType definition)
    {
        var nodes = ArgumentNodes(syntax);
        var parameters = (definition as IHasTypeParameters)?.TypeParametersList;
        var arguments = ResolveArguments(nodes, scope, parameters, definition.FullyQualifiedName == WellKnownTypes.Array.FullyQualifiedName);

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

    private IMistType ResolveRetainedElement(TypeArgumentNode argument, SingleTypeRefNode referent, IReadOnlyList<SingleTypeRefNode> rest,
        OwnershipKind mode, Scope scope, bool allowsLease)
    {
        if(!allowsLease)
        {
            ReportResolutionFailure(ProgramModelDiagnostics.BorrowedElementPosition, argument, null);
            return ErrorType.Instance;
        }

        var qualified = Interner.GetOrCreateQualifiedType(Resolve(referent, scope), mode);
        return rest.Count == 0 ? qualified : Interner.GetOrCreateUnionType([qualified, .. rest.Select(alternative => Resolve(alternative, scope))]);
    }

    private static List<TypeArgumentNode> ArgumentNodes(TypeArgumentListNode syntax)
    {
        return [syntax.TypeArgument, .. syntax.TypeArguments];
    }

    private List<IMistType> ResolveArguments(List<TypeArgumentNode> nodes, Scope scope, IReadOnlyList<TypeParameter>? parameters, bool array = false)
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

            var projects = slot?.ProjectedOwnership is not null;
            ResolveTypeArgument(nodes[i], scope, arguments, allowsLease: (array && i == 0) || projects, projects: projects);

            if(slot is not null && RefinementArgumentFor(arguments[^1], slot) is { } refinement)
            {
                arguments[^1] = refinement;
            }
        }

        return arguments;
    }
}