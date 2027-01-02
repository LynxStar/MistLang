using System.Collections.Immutable;
using System.Diagnostics;
using Mist.Common.Diagnostics;
using Mist.Generated;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramModel.Construction.Members;

internal static class DeclarationModifierPlacement
{
    public static IEnumerable<MistDiagnostic> Refusals(SyntaxNode declaration, ImmutableArray<ModifierNode> modifiers)
    {
        return DeclarationPlacement.Refusals(declaration, modifiers).Select(Descriptor);
    }

    public static MistDiagnostic Descriptor(ModifierRefusal refusal)
    {
        return refusal switch
        {
            ModifierRefusal.ConflictingDisciplines => ProgramModelDiagnostics.ConflictingDisciplineModifiers,
            ModifierRefusal.StampableOffStruct => ProgramModelDiagnostics.StampableRequiresStruct,
            ModifierRefusal.PureAndLocal => ProgramModelDiagnostics.PureAndLocal,
            ModifierRefusal.ReadonlyImpliedByPure => ProgramModelDiagnostics.ReadonlyImpliedByPure,
            ModifierRefusal.MisplacedPurity => ProgramModelDiagnostics.PurityModifierPlacement,
            ModifierRefusal.LocalWithoutInstance => ProgramModelDiagnostics.LocalRequiresInstance,
            ModifierRefusal.AsyncOnType => ProgramModelDiagnostics.AsyncOnlyOnMethods,
            ModifierRefusal.RefOnOperator => DeclarationModifierDiagnostics.RefOnOperator,
            ModifierRefusal.SealedOnOperator => DeclarationModifierDiagnostics.SealedOnOperator,
            ModifierRefusal.ReadonlyOnOperator => DeclarationModifierDiagnostics.ReadonlyOnOperator,
            ModifierRefusal.OwnedOnOperator => DeclarationModifierDiagnostics.OwnedOnOperator,
            ModifierRefusal.AffineOnOperator => DeclarationModifierDiagnostics.AffineOnOperator,
            ModifierRefusal.RefOnField => DeclarationModifierDiagnostics.RefOnField,
            _ => throw new UnreachableException(),
        };
    }
}