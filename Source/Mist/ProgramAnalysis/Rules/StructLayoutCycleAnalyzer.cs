using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class StructLayoutCycleAnalyzer : IProgramAnalyzer
{
    public string Id => "struct-layout-checks";

    public void Analyze(AnalysisContext context)
    {
        Report(context, Decide(context.Types));
    }

    internal static IReadOnlyList<StructLayoutCycle> Decide(IEnumerable<MistType> types)
    {
        // A newtype repeats its source's slots, so a struct with slots of its own answers first.
        var structs = types.OfType<StructType>().OrderBy(type => type is TupleNewtype or { CloneSource: not null }).ToArray();
        var broken = new HashSet<(StructType Owner, string? Slot)>();
        var cycles = new List<StructLayoutCycle>();
        var contents = new InlineContents(structs, broken);

        foreach(var owner in structs.Where(contents.IsCyclic).ToArray())
        {
            foreach(var slot in ValueStorage.Describe(owner).Fields)
            {
                if(contents.Holds(slot.Type, owner))
                {
                    breakAt(owner, slot.Name, Slot(owner, slot.Name));
                }
            }
        }

        foreach(var owner in structs.Where(contents.IsCyclic).ToArray())
        {
            if(contents.IsCyclic(owner))
            {
                breakAt(owner, null, new StructLayoutCycle(owner, "Base", owner.BaseType!.Name, InheritanceCycleAnalyzer.Site(owner, owner.BaseType)));
            }
        }

        return cycles;

        void breakAt(StructType owner, string? slot, StructLayoutCycle cycle)
        {
            if(owner.CloneSource is not StructType source || !broken.Contains((source, slot)))
            {
                cycles.Add(cycle);
            }

            _ = broken.Add((owner, slot));
            contents = new InlineContents(structs, broken);
        }
    }

    internal static void Report(AnalysisContext context, IReadOnlyList<StructLayoutCycle> cycles)
    {
        foreach(var cycle in cycles)
        {
            SlotValue[] arguments = [new EnumValue(cycle.Kind), new NameValue(cycle.Member), DiagnosticSnapshot.Type(cycle.Owner)];
            if(cycle.Node is { } node)
            {
                context.Report(ProgramAnalysisDiagnostics.StructContainsItself, node, [], arguments);
            }
            else
            {
                context.ReportAtProject(ProgramAnalysisDiagnostics.StructContainsItself, cycle.Owner.Assembly, arguments);
            }
        }
    }

    private static StructLayoutCycle Slot(StructType owner, string name)
    {
        var property = owner.PropertiesList.Find(property => property.Name == name);
        var node = property?.DeclarationNode ?? owner.FieldsList.Find(field => field.Name == name)?.DeclarationNode ?? Declarations.NodeOf(owner);
        var member = owner is TupleNewtype ? TupleType.PositionalName(owner.FieldsList.FindIndex(field => field.Name == name) + 1) : name;
        return new StructLayoutCycle(owner, property is null ? "Field" : "Property", member, node);
    }
}

internal sealed record StructLayoutCycle(StructType Owner, string Kind, string Member, SyntaxNode? Node);