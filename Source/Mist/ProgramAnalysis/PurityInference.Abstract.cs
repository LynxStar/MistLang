using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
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
            var reaches = concrete.BaseAbstractTypes.Concat(concrete.ConformancesList.Select(conformance => conformance.AbstractType));

            foreach(var (closing, definition, substitution) in ConformanceAnalyzer.ReachedTypes(reaches, interner, concrete))
            {
                if(!ReferenceEquals(definition, abstractType))
                {
                    continue;
                }

                if(slot is Method clone && CloneCalls.IsSlot(clone) && ReferenceEquals(concrete.DerivedCloneConformance, closing)
                    && seeded.DerivedCloneDispatch?.Value.ContainsKey(concrete) == false)
                {
                    continue;
                }

                var answering = slot switch
                {
                    Method method => AnsweringMethod(concrete, closing, method, substitution),
                    PropertyAccessor accessor => QualifiedAccessor(concrete, closing, accessor, substitution) ?? AnsweringAccessor(concrete, accessor, substitution, interner),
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

    private object? AnsweringMethod(ConcreteType concrete, IMistType closing, Method slot, TypeSubstitution substitution)
    {
        if(QualifiedAnswers.Method(flowGraphs.Clones, concrete, closing, slot, substitution, interner) is { } qualified)
        {
            return closeAnswer(qualified, TypeSubstitution.Empty).WithQualifiedSource(concrete);
        }

        var fillers = FillersOf(concrete);
        var mapped = concrete.ConformancesList.SelectMany(conformance => conformance.Mappings).OfType<MethodMapping>()
            .Where(mapping => mapping.TargetName == slot.Name && Declares(mapping.Declarer, slot.DeclaringType))
            .Select(mapping => (mapping.Source, Closing: ConformanceAnswers.SourceClosing(mapping.Source, fillers)))
            .FirstOrDefault(mapping => SlotSignatures.Answers(flowGraphs.Clones, slot, mapping.Source, substitution, mapping.Closing, interner));

        if(mapped.Source is { } source)
        {
            return closeAnswer(source, mapped.Closing);
        }

        if(SlotSignatures.ExactFirst(fillers, slot, substitution, interner).FirstOrDefault(candidate => candidate.Method is { } method && method.Name == slot.Name
            && SlotSignatures.Answers(flowGraphs.Clones, slot, method, substitution, candidate.Substitution, interner)) is { Method: { } ordinary } filler)
        {
            return closeAnswer(ordinary, filler.Substitution);
        }

        return SlotFillers.MatchesSynthesizedDrop(slot, substitution, interner) && SlotFillers.HasSynthesizedDrop(flowGraphs.Clones, concrete)
            ? new SynthesizedAnswer(concrete, substitution)
            : null;

        ConformanceAnswers.MethodAnswer closeAnswer(Method member, TypeSubstitution sourceClosing)
        {
            return new ConformanceAnswers.MethodAnswer(member, sourceClosing, SlotSignatures.Closing(slot, member, substitution));
        }
    }

    private PropertyAccessor? QualifiedAccessor(ConcreteType concrete, IMistType closing, PropertyAccessor slot, TypeSubstitution substitution)
    {
        var owner = accessors[slot];

        return owner.Property is { } property && QualifiedAnswers.Property(flowGraphs.Clones, concrete, closing, property, substitution, interner) is { } answering
            ? owner.IsSetter ? answering.Setter : answering.Getter
            : null;
    }

    private static bool Declares(IMistType declarer, MemberType? slotOwner)
    {
        return ReferenceEquals(PurityJudge.DefinitionOf(declarer), slotOwner);
    }

    private PropertyAccessor? AnsweringAccessor(ConcreteType concrete, PropertyAccessor slot, TypeSubstitution substitution, TypeInterner interner)
    {
        var owner = accessors[slot];
        var fillers = FillersOf(concrete);

        if(owner.Property is { } property)
        {
            var mapped = concrete.ConformancesList.SelectMany(conformance => conformance.Mappings).OfType<PropertyMapping>()
                .FirstOrDefault(mapping => mapping.TargetName == property.Name && Declares(mapping.Declarer, property.DeclaringType)
                    && SlotSignatures.Agree(
                        substitution.Apply(property.Type, interner),
                        ConformanceAnswers.SourceClosing(mapping.Source, fillers).Apply(mapping.Source.Type, interner)));

            var answering = mapped?.Source
                ?? fillers.Find(filler => filler.Property is { } candidate && candidate.Name == property.Name
                    && SlotSignatures.Agree(substitution.Apply(property.Type, interner), filler.Substitution.Apply(candidate.Type, interner)))?.Property;

            return owner.IsSetter ? answering?.Setter : answering?.Getter;
        }

        var answered = ConformanceAnswers.Indexer(owner.Indexer!, substitution, fillers, interner);

        return owner.IsSetter ? answered?.Setter : answered?.Getter;
    }

    private List<ConformanceAnalyzer.Filler> FillersOf(ConcreteType concrete)
    {
        if(!fillers.TryGetValue(concrete, out var known))
        {
            known = ConformanceAnalyzer.Fillers(concrete).ToList();
            fillers[concrete] = known;
        }

        return known;
    }

    private sealed record SynthesizedAnswer(ConcreteType Receiver, TypeSubstitution Target);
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