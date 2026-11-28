using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class OwnedFieldTypeAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        var clones = context.Model.Clones;

        foreach(var type in context.Types.OfType<ConcreteType>().Where(type => !type.IsIntrinsic))
        {
            if(!OwnedTypes.IsOwnedType(type, clones))
            {
                foreach(var field in OwnedFieldTypes.OrdinaryHolds(type, clones))
                {
                    if((field.DeclarationNode ?? Declarations.NodeOf(type)) is { } held)
                    {
                        context.Report(
                            ProgramAnalysisDiagnostics.OwnedValueInOrdinaryType, held, [],
                            new NameValue(field.Name), DiagnosticSnapshot.Type(type), DiagnosticSnapshot.Type(field.Type), new TextValue(Remedy(type, clones)));
                    }
                }

                continue;
            }

            foreach(var violation in OwnedFieldTypes.Of(type, clones))
            {
                if((violation.Slot.DeclarationNode ?? Declarations.NodeOf(type)) is { } at)
                {
                    context.Report(
                        ProgramAnalysisDiagnostics.OwnedFieldType, at, [],
                        new EnumValue(violation.Slot.Property is null ? "Field" : "Property"),
                        new NameValue(violation.Slot.Name),
                        DiagnosticSnapshot.Type(type), DiagnosticSnapshot.Type(violation.Type), new NameValue(violation.Reason));
                }
            }
        }
    }

    internal static string Remedy(ConcreteType holder, CloneDerivation? clones = null)
    {
        var name = TypeDisplay.Mist(holder);
        var needed = DeclarationTiers.AlsoNeeded(holder, clones);

        if(!DeclarationTiers.DeclarableAlone(holder))
        {
            return $"Change the field's type: '{name}' cannot be declared owned.";
        }

        return DeclarationTiers.UndeclarableBase(holder) is { } blocker
            ? $"Change the field's type: '{name}' derives from '{TypeDisplay.Mist(blocker)}', which cannot be declared owned."
            : DeclarationTiers.Bases(holder).Count == 0 ? $"Declare '{name}' 'owned'{needed}, or change the field's type." : $"Declare '{name}' and its base classes 'owned'{needed}, or change the field's type.";
    }
}