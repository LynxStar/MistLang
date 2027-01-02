using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed partial class ScopeResolver
{
    internal Action<TypeParameter, Func<bool>>? ConstraintCompleter { get; set; }

    private TypeParameter? AssociatedReceiver(QualifiedIdentifierNode name, Scope scope)
    {
        return name.IDENTIFIERs.Length == 1
            && TryLookupType(name.IDENTIFIER.Lexeme, scope) is TypeParameter receiver
            && receiver is not (TypeSlot or AssociatedType)
                ? receiver : null;
    }

    private (IMistType? Slot, bool FoundName) ResolveAssociatedType(
        TypeParameter receiver, string name, int arity, TypeArgumentListNode? typeArguments, Scope scope, Storm.Runtime.SyntaxNode node)
    {
        var lookup = new SlotLookup(name, arity);
        if(!findSlot())
        {
            ConstraintCompleter?.Invoke(receiver, findSlot);
        }

        if(lookup.Match is not TypeSlot slot || lookup.Closing is not { } closing)
        {
            return (null, lookup.FoundName);
        }

        var arguments = typeArguments is null ? [] : ResolveTypeArguments(typeArguments, scope, slot);
        if(typeArguments is not null)
        {
            context.ProgramModel.ConstructorConstraintClosures.RecordType(slot, arguments, node, closing as ConstructedType, scope);
        }

        return (TypeSlots.Reference(receiver, slot, closing, arguments, Interner), lookup.FoundName);

        bool findSlot()
        {
            using var abstracts = new SlotAbstracts(Interner, AbstractCompleter);
            return lookup.Find(new SlotWalk(receiver, abstracts));
        }
    }
}