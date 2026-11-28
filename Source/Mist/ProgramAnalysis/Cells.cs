using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis;

/// <summary>
/// What an async member holds through a cell (ownership-v3 Requirement 7.1 to 7.3 with 12.2): every <c>ref</c> parameter it
/// may write, bare or <c>borrowed</c>, every parameter it borrows by location, and the struct receiver it changes. Its task
/// holds the cell, the caller's location gets the cell's value back before the task completes, and the caller stays lent
/// until then, so the task changes the caller's value as a synchronous call would. A <c>readonly ref</c> parameter it never
/// writes, so its task takes the value itself (<see cref="ByValue"/>). Decided from the declaration alone, so a slot and the
/// members that fill it agree.
/// </summary>
internal static class Cells
{
    public static IEnumerable<Parameter> Of(Method member)
    {
        return member.Modifiers.IsAsync ? member.ParametersList.Where(Holds) : [];
    }

    public static bool Holds(Parameter parameter)
    {
        return parameter.Modifier is { IsRef: true, IsReadonly: false } || LendingConvention.ByLocation(parameter);
    }

    public static IEnumerable<Parameter> ByValue(Method member)
    {
        return member.Modifiers.IsAsync ? member.ParametersList.Where(parameter => parameter.Modifier is { IsRef: true, IsReadonly: true }) : [];
    }

    public static bool HoldsThis(Method member, ThisTiers tiers)
    {
        return member.Modifiers.IsAsync && StructReceivers.Changes(member, tiers);
    }
}