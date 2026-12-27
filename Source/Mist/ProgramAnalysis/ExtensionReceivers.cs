using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis;

internal static class ExtensionReceivers
{
    public static LocalVariable? Input(Method method)
    {
        return method.Modifiers.IsStatic ? null : method.DeclaringBlock?.Receiver;
    }

    public static IMistType? BorrowedLocation(Method method, CloneDerivation clones, Func<Method, ThisTier> level)
    {
        var declaration = method.SourceDeclaration ?? method;
        return !declaration.Modifiers.IsStatic
            && declaration.DeclaringBlock?.Receiver is { Type: var type }
            && OwnedTypes.IsValue(Requirement.Unrefined(type))
            && OwnedTypes.IsOwnedType(type, clones)
            && level(declaration) == ThisTier.Borrowed
                ? type
                : null;
    }
}