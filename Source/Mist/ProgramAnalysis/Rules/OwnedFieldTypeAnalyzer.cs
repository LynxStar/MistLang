using Mist.Common.Diagnostics;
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
                            new NameValue(field.Name), DiagnosticSnapshot.Type(type), DiagnosticSnapshot.Type(field.Type));
                    }
                }

                continue;
            }

            foreach(var violation in OwnedFieldTypes.Of(type, clones))
            {
                if(((violation.InheritedFrom is null ? violation.Slot.DeclarationNode : null) ?? Declarations.NodeOf(type)) is { } at)
                {
                    context.Report(
                        ProgramAnalysisDiagnostics.OwnedFieldType, at, [],
                        new EnumValue(violation.Slot.Property is null ? "Field" : "Property"),
                        new NameValue(violation.InheritedFrom is { } inheritedFrom ? $"{TypeDisplay.Mist(inheritedFrom)}.{violation.Slot.Name}" : violation.Slot.Name),
                        DiagnosticSnapshot.Type(type), DiagnosticSnapshot.Type(violation.Type), new NameValue(violation.Reason));
                }
            }
        }
    }
}