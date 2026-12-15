using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed partial class ScopeResolver
{
    internal Action<TypeParameter, Func<bool>>? ConstraintCompleter { get; set; }

    private static TypeParameter? AssociatedReceiver(QualifiedIdentifierNode name, Scope scope)
    {
        return name.IDENTIFIERs.Length == 1
            && TryLookupType(name.IDENTIFIER.Lexeme, scope) is TypeParameter receiver
            && receiver is not (TypeSlot or AssociatedType)
                ? receiver : null;
    }

    private IMistType? ResolveAssociatedType(
        TypeParameter receiver, string name, int arity, TypeArgumentListNode? typeArguments, Scope scope, Storm.Runtime.SyntaxNode node,
        out bool foundName)
    {
        var hasName = false;
        (TypeSlot Slot, IMistType Closing)? match = null;
        if(!findSlot())
        {
            ConstraintCompleter?.Invoke(receiver, findSlot);
        }

        foundName = hasName;
        if(match is not { } found)
        {
            return null;
        }

        var arguments = typeArguments is null ? [] : ResolveTypeArguments(typeArguments, scope, found.Slot);
        if(typeArguments is not null)
        {
            context.ProgramModel.ConstructorConstraintClosures.RecordType(found.Slot, arguments, node, found.Closing as ConstructedType, scope);
        }

        return TypeSlots.Reference(receiver, found.Slot, found.Closing, arguments, Interner);

        bool findSlot()
        {
            foreach(var (slot, closing) in TypeSlots.Through(receiver, Interner, AbstractCompleter))
            {
                if(MistType.StripArity(slot.Name) == name)
                {
                    hasName = true;
                    if(slot.TypeParametersList.Count == arity)
                    {
                        match = (slot, closing);
                        return true;
                    }
                }
            }

            return false;
        }
    }
}