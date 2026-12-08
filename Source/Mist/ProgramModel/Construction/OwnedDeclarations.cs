using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction;

/// <summary>
/// Whether a declaration makes its type an Owned_Type (ownership-v3 glossary and Requirement 1.2): written
/// <c>owned</c>, <c>linear</c> or <c>affine</c>, or a subclass of a type that is. The program model reads it to
/// give a derived <c>Clone</c> its signature and to judge which fields a derivation treats as owned, before any
/// analysis runs, so it lives here rather than in Stage 5.
/// </summary>
internal static class OwnedDeclarations
{
    public static bool IsOwned(IMistType? type)
    {
        var visited = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);

        for(var current = DefinitionOf(type) as ConcreteType; current is not null && visited.Add(current); current = DefinitionOf(current.BaseType) as ConcreteType)
        {
            if(current.IsOwned || current.Discipline is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine)
            {
                return true;
            }
        }

        return false;
    }

    public static bool Holds(Field field)
    {
        return !field.Modifiers.IsStatic && IsOwned(field.DeclaringType);
    }

    private static IMistType? DefinitionOf(IMistType? type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }
}