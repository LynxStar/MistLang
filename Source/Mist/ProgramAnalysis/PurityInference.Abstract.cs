using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed partial class PurityInference
{
    public IReadOnlyList<object> AnswersTo(object slot, AbstractType abstractType)
    {
        return Settled(() => ImplementationsOf(slot, abstractType)
            .Select(answer => answer switch
            {
                ConformanceAnswers.MethodAnswer method => method.Member,
                SynthesizedAnswer synthesized => synthesized.Receiver,
                _ => answer,
            }).ToArray());
    }

    private IReadOnlyList<object> ImplementationsOf(object slot, AbstractType abstractType)
    {
        if(implementations.TryGetValue(slot, out var known))
        {
            return known;
        }

        var found = new List<object>();

        foreach(var concrete in seeded.Types.OfType<ConcreteType>())
        {
            foreach(var slots in flowGraphs.FillsOf(concrete, interner).Through(abstractType))
            {
                if(slot is Method clone && CloneCalls.IsSlot(clone) && ReferenceEquals(concrete.DerivedCloneConformance, slots.Closing)
                    && seeded.DerivedCloneDispatch?.Value.ContainsKey(concrete) == false)
                {
                    continue;
                }

                object? answering = slot switch
                {
                    Method method => slots.PossibleMethod(method),
                    PropertyAccessor accessor when accessors[accessor] is var owner => slots.PossibleAccessor(owner.Property, owner.Indexer, owner.IsSetter),
                    _ => null,
                };

                if(answering is not null)
                {
                    found.Add(answering);
                }
            }
        }

        implementations[slot] = found;
        return found;
    }

    internal CloneImplementationRefusal? RefusingCloneImplementation(Method slot, ScopeKind kind, Origin receiver)
    {
        slot = slot.SourceDeclaration ?? slot;

        if(slot.DeclaringType is not AbstractType abstractType || !CloneCalls.IsSlot(slot))
        {
            return null;
        }

        var method = Settled(() => ImplementationsOf(slot, abstractType).OfType<ConformanceAnswers.MethodAnswer>()
            .FirstOrDefault(filler => !PurityJudge.Admits(kind, Through(slot, filler), receiver)))?.Member;
        if(method is null)
        {
            return null;
        }

        var dispatch = method is { IsDerivedClone: true, DeclaringType: ConcreteType concrete }
            ? seeded.DerivedCloneDispatch?.Value.GetValueOrDefault(concrete)
            : null;
        return new CloneImplementationRefusal(method, dispatch);
    }
}

internal sealed record CloneImplementationRefusal(Method Method, CloneDispatch.Evidence? Dispatch)
{
    public string Describe()
    {
        var reason = Dispatch switch
        {
            { UnresolvedArgument: { } argument } => $"dispatch unresolved because type argument '{argument.Name}' is open",
            { Escaped: true } => "dispatch unresolved because an escaped callable may be invoked",
            not null => "established dispatch",
            null when Method.IsDerivedClone => "possible derived dispatch",
            _ => "explicit implementation",
        };
        return $"implementation '{Method.DeclaringType?.FullyQualifiedName}.{Method.Name}' ({reason})";
    }
}