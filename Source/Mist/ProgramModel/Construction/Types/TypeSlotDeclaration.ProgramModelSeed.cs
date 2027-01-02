using System.Collections.Immutable;
using Mist.Generated;
using Mist.ProgramModel.Contracts;

namespace Mist.ProgramModel.Construction.Types;

internal interface ITypeSlotDeclarationSite
{
    IReadOnlyList<ITypeSlot> Slots();
    string StripArity(string name);
    string ArityName(string name, int arity);
    void RefuseModifiers(AssociatedTypeSlotDeclarationNode node);
    void RefuseDuplicate(AssociatedTypeSlotDeclarationNode node, string name);
    ITypeSlot Create(string name, int ordinal);
    void Populate(ITypeSlot slot, TypeParameterListNode? parameters);
    void ResolveBound(ITypeSlot slot, ConstraintListNode bound);
    void ResolveWhere(ITypeSlot slot, ImmutableArray<WhereClauseNode> clauses);
    void Publish(ITypeSlot slot);
}

internal static class TypeSlotDeclaration
{
    public static void Resolve(AssociatedTypeSlotDeclarationNode declaration, ITypeSlotDeclarationSite site)
    {
        var name = declaration.Name.Lexeme;
        if(!declaration.Modifiers.IsDefaultOrEmpty)
        {
            site.RefuseModifiers(declaration);
        }

        var slots = site.Slots();
        for(var i = 0; i < slots.Count; i++)
        {
            if(site.StripArity(slots[i].Name) == name)
            {
                site.RefuseDuplicate(declaration, name);
                return;
            }
        }

        var registeredName = name;
        if(declaration.TypeParams is TypeParameterListNode parameters)
        {
            registeredName = site.ArityName(name, 1 + parameters.TypeParameters.Length);
        }

        var slot = site.Create(registeredName, slots.Count);
        site.Populate(slot, declaration.TypeParams);
        if(declaration.ConstraintClause is ConstraintListNode bound)
        {
            site.ResolveBound(slot, bound);
        }

        site.ResolveWhere(slot, declaration.Group0?.SlotWhereConstraints ?? new ImmutableArray<WhereClauseNode>());
        site.Publish(slot);
    }
}