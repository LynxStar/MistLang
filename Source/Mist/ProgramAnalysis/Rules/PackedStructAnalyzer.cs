using System.Globalization;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Packing;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class PackedStructAnalyzer : IProgramAnalyzer
{
    public string Id => "packed-structs";

    public void Analyze(AnalysisContext context)
    {
        foreach(var type in context.Types.OfType<StructType>())
        {
            if(type.Packed is not { } storage || type.DeclarationNode is not { } declaration || PackedLayout.Of(type) is not { } layout)
            {
                continue;
            }

            if(storage.Bits == 0)
            {
                context.Report(ProgramAnalysisDiagnostics.PackedStorageNotANumber, storage.Node, [], new NameValue(type.Name), new NameValue(storage.Keyword));
                continue;
            }

            foreach(var (field, reason) in layout.Unsized)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.PackedFieldHasNoWidth, field.DeclarationNode ?? declaration, [],
                    new NameValue(field.Name), new NameValue(type.Name), new NameValue(TypeDisplay.Mist(field.Type)), new NameValue(reason));
            }

            if(layout.Slots.FirstOrDefault(slot => slot.Offset + slot.Width > storage.Bits) is { } over)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.PackedStructTooWide, over.Field.DeclarationNode ?? declaration, [],
                    new NameValue(type.Name), new NameValue(layout.UsedBits.ToString(CultureInfo.InvariantCulture)), new NameValue(storage.Keyword),
                    new NameValue(storage.Bits.ToString(CultureInfo.InvariantCulture)), new NameValue(over.Field.Name));
            }

            foreach(var field in type.FieldsList.Where(field => !field.Modifiers.IsStatic))
            {
                if(PackedLayout.Written(field) is { } written && PackedLayout.Needed(field) is { } needed && written < needed)
                {
                    context.Report(
                        ProgramAnalysisDiagnostics.PackedMemberNotBuilt, field.DeclarationNode ?? declaration, [],
                        new NameValue(type.Name),
                        new NameValue($"field '{field.Name}' written as {written} bits when its type '{TypeDisplay.Mist(field.Type)}' needs {needed}; narrowing a type by its width"));
                }
            }

            foreach(var field in type.FieldsList.Where(field => !field.Modifiers.IsStatic && field.Initializer is not null))
            {
                context.Report(
                    ProgramAnalysisDiagnostics.PackedMemberNotBuilt, field.DeclarationNode ?? declaration, [],
                    new NameValue(type.Name), new NameValue($"an initializer on field '{field.Name}'"));
            }

            if(type.BaseType is not null)
            {
                context.Report(ProgramAnalysisDiagnostics.PackedMemberNotBuilt, declaration, [], new NameValue(type.Name), new NameValue("a base struct"));
            }

            if(type.PropertiesList.Exists(property => !property.Modifiers.IsStatic && property.HasBackingStorage))
            {
                context.Report(ProgramAnalysisDiagnostics.PackedMemberNotBuilt, declaration, [], new NameValue(type.Name), new NameValue("a stored property"));
            }
        }
    }
}
