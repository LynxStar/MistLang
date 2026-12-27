using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class PackSlotAnswers
{
    public static ILookup<Method, Method> Of(ProgramModelClass model)
    {
        return model.TypesByFQN.Values.OfType<ConcreteType>().Where(type => type.Assembly.Kind != MistAssemblyKind.Ambient)
            .SelectMany(Of).Distinct().ToLookup(pair => pair.Slot, pair => pair.Answer);
    }

    private static IEnumerable<(Method Slot, Method Answer)> Of(ConcreteType type)
    {
        List<ConformanceAnalyzer.Filler>? fillers = null;

        foreach(var (closing, definition, substitution, conformance) in QualifiedAnswers.Reached(type))
        {
            foreach(var slot in definition.MethodsList.Where(slot => !slot.Modifiers.IsStatic && slot.TypeParametersList.Exists(parameter => parameter.IsPack)))
            {
                fillers ??= [.. ConformanceAnalyzer.Fillers(type)];

                if(ConformanceAnswers.Method(EmissionFlow.Graphs.Clones, slot, substitution, fillers, conformance, interner: null, type, closing) is { Member: var answer })
                {
                    yield return (slot, answer.SourceDeclaration ?? answer);
                }
            }
        }
    }
}