using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class InheritedDefaultConformances
{
    public static IEnumerable<IMistType> ReimplementedBy(ClassType type)
    {
        if(type.BaseType is not { } baseType || type.MethodsList.Count == 0)
        {
            yield break;
        }

        var declared = ConformanceAnalyzer.Fillers(type)
            .Where(filler => ReferenceEquals(filler.Method?.DeclaringType, type)).ToList();

        if(declared.Count == 0)
        {
            yield break;
        }

        var inherited = ConformanceAnalyzer.Fillers(baseType).ToList();
        var listed = AbstractInheritance.Reached(SlotLift.Reached(type), interner: null)
            .Select(entry => entry.Type).ToList();

        foreach(var (closing, definition, substitution, mappings) in QualifiedAnswers.Reached(baseType))
        {
            // C# keeps the base's interface map unless the class reimplements the interface.
            if(!listed.Exists(each => ContextKeys.Same(each, closing))
                && definition.MethodsList.Exists(slot =>
                    slot is { Body: not null, Modifiers.IsStatic: false }
                    && ConformanceAnswers.Method(EmissionFlow.Graphs.Clones, slot, substitution, declared, mappings: null, interner: null) is not null
                    && ConformanceAnswers.Method(EmissionFlow.Graphs.Clones, slot, substitution, inherited, mappings, interner: null, type, closing) is null))
            {
                yield return closing;
            }
        }
    }
}