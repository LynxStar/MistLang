using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// The call-site rules of a slot borrow (ownership-v3 Requirement 7.3, 7.4 and 7.6): the argument is written <c>ref</c>
/// (<see cref="ProgramAnalysisDiagnostics.SlotBorrowWithoutRef"/>), its location is declared with exactly the parameter's type
/// (<see cref="ProgramAnalysisDiagnostics.SlotBorrowTypeDiffers"/>), and it is an Owning_Slot
/// (<see cref="ProgramAnalysisDiagnostics.NotAnOwningSlot"/>). Whether the slot is Live when it is lent is the flow's.
/// </summary>
internal sealed class SlotBorrowAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        var tiers = new ThisTiers();

        foreach(var site in SlotBorrowArguments.All(context))
        {
            var argument = site.Argument;
            var location = SlotBorrowArguments.Location(argument);

            if(SlotBorrowArguments.NeedsRef(site.WrittenRef, site.Parameter.Modifier))
            {
                context.Report(
                    ProgramAnalysisDiagnostics.SlotBorrowWithoutRef, argument.Node, [argument],
                    new NameValue(site.Parameter.Name), new NameValue(OwnershipFlow.Spelled(location) ?? "the argument"));
            }

            if(site.ParameterType is { } parameterType && StorageLocations.NotALocation(location) is null
                && SlotBorrowArguments.DeclaredType(location) is var declared && Judged(declared) && Judged(parameterType)
                && SlotBorrowArguments.TypeDiffers(declared, parameterType))
            {
                context.Report(
                    ProgramAnalysisDiagnostics.SlotBorrowTypeDiffers, argument.Node, [argument],
                    new NameValue(OwnershipFlow.Spelled(location) ?? "the argument"), DiagnosticSnapshot.Type(declared),
                    new NameValue(site.Parameter.Name), DiagnosticSnapshot.Type(parameterType));
            }

            var root = context.RootOf(argument);
            var slot = SlotRoot.Of(location, LocalOwnership.For(root ?? argument), tiers, context.MemberOf(argument), root);

            if(OwningSlots.Why(slot) is { } reason)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.NotAnOwningSlot, argument.Node, [argument],
                    new EnumValue("lend the slot of"), new NameValue(slot.Location), new EnumValue(reason));
            }
        }
    }

    private static bool Judged(IMistType type)
    {
        return type is not ErrorType;
    }
}