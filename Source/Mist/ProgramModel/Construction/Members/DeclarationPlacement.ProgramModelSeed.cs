using System.Collections.Immutable;
using Mist.Generated;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramModel.Construction.Members;

internal static class DeclarationPlacement
{
    public static IReadOnlyList<ModifierRefusal> Refusals(SyntaxNode declaration, ImmutableArray<ModifierNode> modifiers)
    {
        var refusals = new List<ModifierRefusal>();
        if(modifiers.IsDefaultOrEmpty)
        {
            return refusals;
        }

        var writesRef = modifiers.Any(modifier => modifier is RefModifierModifierNode);
        foreach(var modifier in modifiers)
        {
            if(RefusalOf(declaration, modifier, writesRef) is { } refusal && !refusals.Contains(refusal))
            {
                refusals.Add(refusal);
            }
        }

        return refusals;
    }

    private static ModifierRefusal? RefusalOf(SyntaxNode declaration, ModifierNode modifier, bool writesRef)
    {
        return (declaration, modifier) switch
        {
            (EnumDeclarationNode or TypeAliasDeclarationNode or NewtypeDeclarationNode or TypeBodyDeclarationNode, AsyncModifierModifierNode)
                => ModifierRefusal.AsyncOnType,
            (OperatorDeclarationNode, RefModifierModifierNode) => ModifierRefusal.RefOnOperator,
            (OperatorDeclarationNode, SealedModifierModifierNode) => ModifierRefusal.SealedOnOperator,
            (OperatorDeclarationNode, ReadonlyModifierModifierNode) when !writesRef => ModifierRefusal.ReadonlyOnOperator,
            (OperatorDeclarationNode, OwnedModifierModifierNode) => ModifierRefusal.OwnedOnOperator,
            (OperatorDeclarationNode, AffineModifierModifierNode) => ModifierRefusal.AffineOnOperator,
            (FieldDeclarationNode, RefModifierModifierNode) => ModifierRefusal.RefOnField,
            _ => null,
        };
    }
}