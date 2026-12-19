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

    private IMistType ResolveStorageArgument(QualifiedTypeArgumentTypeArgumentNode storage, Scope scope, bool allowsLease)
    {
        if(!allowsLease)
        {
            ReportResolutionFailure(ProgramModelDiagnostics.BorrowedElementPosition, storage, null);
            return ErrorType.Instance;
        }

        if(storage.SingleTypeRefs.IsEmpty && storage.StorageAlternatives.IsEmpty)
        {
            return resolvePart(storage.First);
        }

        var alternatives = storage.SingleTypeRefs.Select(part => Resolve(part, scope)).Append(resolvePart(storage.First))
            .Concat(storage.StorageAlternatives.Select(part => part switch
            {
                QualifiedStorageStorageAlternativeNode qualified => resolvePart(qualified.Qualified),
                PlainStorageStorageAlternativeNode plain => Resolve(plain.Plain, scope),
                _ => ErrorType.Instance,
            })).ToList();
        return Interner.GetOrCreateUnionType(alternatives);

        IMistType resolvePart(QualifiedAlternativeNode part)
        {
            var referent = Resolve(part.Referent, scope);
            var mode = part.Qualifier is ReadonlyRefSpecifierOwnershipSpecifierNode ? OwnershipKind.ReadonlyRef : Types.MemberTypeBuilder.ResolveOwnership(part.Qualifier);
            if(mode != OwnershipKind.Owned)
            {
                return Interner.GetOrCreateQualifiedType(referent, mode);
            }

            if(referent is not IQualifiedType && (referent is TypeParameter ? !ClassType.IsSharedRelevant(referent) : OwnedDeclarations.IsOwned(referent)))
            {
                return referent;
            }

            ReportResolutionFailure(ProgramModelDiagnostics.InvalidDisciplineProjection, part, null,
                new TextValue("an owned argument must supply an owning element to a projected slot or array"));
            return ErrorType.Instance;
        }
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
            ResolveTypeArgument(nodes[i], scope, arguments, allowsLease: (array && i == 0) || projects);

            if(slot is not null && RefinementArgumentFor(arguments[^1], slot) is { } refinement)
            {
                arguments[^1] = refinement;
            }
        }

        return arguments;
    }
}