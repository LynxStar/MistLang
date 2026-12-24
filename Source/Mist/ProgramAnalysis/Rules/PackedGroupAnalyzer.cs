using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// What a packed group may not be or hold (packed-structs Requirements 1 to 3 and 5). Each refusal is about the
/// group, its storage type or one entry, and is reported there.
/// </summary>
internal sealed class PackedGroupAnalyzer : IProgramAnalyzer
{
    public string Id => "packed-groups";

    public void Analyze(AnalysisContext context)
    {
        foreach(var type in context.Types.OfType<ConcreteType>())
        {
            if(type is StructType { IsReadonly: true, DeclarationNode: { } declaration } && PackedGroups.Inherited(type).Any())
            {
                context.Report(ProgramAnalysisDiagnostics.PackedGroupInReadonlyStruct, declaration, [], DiagnosticSnapshot.Type(type));
            }

            foreach(var group in type.PackedGroups)
            {
                foreach(var refusal in Refusals(type, group))
                {
                    if((refusal.Entry?.Node ?? (refusal.AtStorage ? group.StorageNode : null) ?? group.Node) is { } at)
                    {
                        context.Report(refusal.Descriptor, at, [], refusal.Values.AsSpan());
                    }
                }
            }
        }
    }

    public static IEnumerable<PackedRefusal> Refusals(ConcreteType owner, PackedGroup group)
    {
        if(owner is not StructType)
        {
            yield return new PackedRefusal(ProgramAnalysisDiagnostics.PackedGroupOutsideStruct, null, [DiagnosticSnapshot.Type(owner)]);
        }
        else if(owner.IsReadonly)
        {
            yield return new PackedRefusal(ProgramAnalysisDiagnostics.PackedGroupInReadonlyStruct, null, [DiagnosticSnapshot.Type(owner)]);
        }

        foreach(var entry in group.Entries)
        {
            foreach(var modifier in entry.Refused)
            {
                yield return new PackedRefusal(ProgramAnalysisDiagnostics.PackedFieldModifier, entry, [new NameValue(entry.Field!.Name), new TextValue(modifier)]);
            }
        }

        foreach(var refusal in PackedLayout.Of(group).Refusals)
        {
            yield return refusal;
        }
    }
}