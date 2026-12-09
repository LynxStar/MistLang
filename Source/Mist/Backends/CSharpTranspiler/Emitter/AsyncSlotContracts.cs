using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class AsyncSlotContracts
{
    public static IEnumerable<(Method Slot, IMistType Contract, Method Member)> Answers(ConcreteType receiver, TypeInterner interner)
    {
        var seen = new HashSet<(Method, IMistType)>();
        List<ConformanceAnalyzer.Filler>? fillers = null;
        foreach(var (owner, _, closing) in ConformanceAnalyzer.ReceiverChain(receiver))
        {
            var contracts = owner.BaseAbstractTypes.Select(type => (Type: (IMistType)type, Mappings: (ConformanceDeclaration?)null))
                .Concat(owner.ConformancesList.Select(conformance => (Type: conformance.AbstractType, Mappings: (ConformanceDeclaration?)conformance)));

            var declared = new List<(Method, IMistType)>();
            foreach(var (type, mappings) in contracts)
            {
                var closed = closing.Apply(type, interner);
                foreach(var (contract, definition, substitution) in ConformanceAnalyzer.ReachedTypes([closed], interner, owner, closing))
                {
                    foreach(var slot in definition.MethodsList)
                    {
                        if(slot.Modifiers.IsStatic || seen.Contains((slot, contract)))
                        {
                            continue;
                        }

                        declared.Add((slot, contract));
                        fillers ??= [.. ConformanceAnalyzer.Fillers(receiver)];
                        if(ConformanceAnswers.Method(slot, substitution, fillers, mappings, interner, receiver) is { } answer)
                        {
                            yield return (slot, contract, answer.Member);
                        }
                    }
                }
            }

            seen.UnionWith(declared);
        }
    }
}