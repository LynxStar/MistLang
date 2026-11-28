using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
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
                            new NameValue(field.Name), DiagnosticSnapshot.Type(type), DiagnosticSnapshot.Type(field.Type), new TextValue(Remedy(type)));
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

    internal static string Remedy(ConcreteType holder)
    {
        var bases = new List<IMistType>();
        var visited = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);

        for(var current = holder.BaseType; current is not null && visited.Add(current); current = (Definition(current) as ConcreteType)?.BaseType)
        {
            if(Definition(current) is MistType { FullyQualifiedName: "System.Object" })
            {
                break;
            }

            bases.Add(current);
        }

        var name = TypeDisplay.Mist(holder);

        return bases.Find(ancestor => !DeclarationTiers.Declarable(ancestor)) is { } fixedBase
            ? $"Change the field's type: '{name}' derives from '{TypeDisplay.Mist(fixedBase)}', which cannot be declared owned."
            : bases.Count == 0 ? $"Declare '{name}' 'owned', or change the field's type." : $"Declare '{name}' and its base classes 'owned', or change the field's type.";
    }

    private static IMistType Definition(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }
}