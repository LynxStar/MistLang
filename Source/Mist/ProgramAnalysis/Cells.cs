using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis;

/// <summary>
/// What an async member holds through a cell (ownership-v3 Requirement 7.1 to 7.3 with 12.2): every <c>ref</c> parameter of an
/// Owned_Value it may write, bare or <c>borrowed</c>, every parameter it borrows by location, and the struct receiver of an
/// Owned_Value it changes. Its task holds the cell, and the caller's location gets the cell's value back before the task
/// completes. Only an Owned_Value is held so, because only its lender stays lent while the task runs (12.2), which keeps the
/// copy in the cell from being seen; any other location an async member would take by reference is refused
/// (<see cref="LentLocationDecision.Asynchronous"/>). A <c>readonly ref</c> Owned_Value it never writes, so its task takes the
/// value itself (<see cref="ByValue"/>). Decided from the declaration alone, so a slot and the members that fill it agree.
/// </summary>
internal static class Cells
{
    public static IEnumerable<Parameter> Of(Method member, CloneDerivation clones)
    {
        return member.Modifiers.IsAsync ? member.ParametersList.Where(parameter => Holds(parameter, clones)) : [];
    }

    public static bool Holds(Parameter parameter, CloneDerivation clones)
    {
        return (parameter.Modifier is { IsRef: true, IsReadonly: false } && OwnedTypes.IsOwnedValue(parameter.Type, clones)) || LendingConvention.ByLocation(parameter);
    }

    public static IEnumerable<Parameter> ByValue(Method member, CloneDerivation clones)
    {
        return member.Modifiers.IsAsync
            ? member.ParametersList.Where(parameter => parameter.Modifier is { IsRef: true, IsReadonly: true } && OwnedTypes.IsOwnedValue(parameter.Type, clones))
            : [];
    }

    public static bool HoldsThis(Method member, ThisTiers tiers, CloneDerivation clones)
    {
        return member.Modifiers.IsAsync && StructReceivers.Changes(member, tiers) && ReceiverType(member) is { } receiver && OwnedTypes.IsOwnedValue(receiver, clones);
    }

    public static IMistType? ReceiverType(Method member)
    {
        return ThisTiers.ValueReceiver(member)?.Type ?? (member.SourceDeclaration ?? member).DeclaringType;
    }
}