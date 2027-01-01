using System.Collections.Concurrent;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis;

internal sealed partial class ConformanceFills
{
    private readonly IReadOnlyList<(ClosedSlots Slots, ConformanceDeclaration? Declaration)> paths;
    private readonly IReadOnlyList<ClosedSlots> combined;
    private readonly Lazy<IReadOnlyList<SlotFill>> native;
    private readonly Lazy<bool> hasDrop;

    public ConformanceFills(CloneDerivation clones, ConcreteType concrete, TypeInterner interner)
    {
        var known = new List<ClosedSlots>();
        var roots = concrete.BaseAbstractTypes;
        Fillers = [.. ConformanceAnalyzer.Fillers(concrete)];
        Receiver = concrete;
        hasDrop = new(() => SlotFillers.HasSynthesizedDrop(clones, concrete));
        Bases = reach(roots);
        var reached = roots.Select(type => type.FullyQualifiedName).ToHashSet(StringComparer.Ordinal);
        var declarations = concrete.ConformancesList.Select(declaration => (Declaration: declaration, Slots: reach([declaration.AbstractType]),
            Redundant: !reached.Add(declaration.AbstractType.FullyQualifiedName))).ToList();
        Conformances = declarations;
        paths = [.. roots.SelectMany(root => roots.Count == 1 ? Bases : reach([root])).Select(slots => (slots, (ConformanceDeclaration?)null)),
            .. declarations.SelectMany(each => each.Slots.Select(slots => (slots, (ConformanceDeclaration?)each.Declaration)))];
        combined = declarations.Count == 0 ? Bases : reach(TypeSlots.Reached(concrete));
        native = new(() => [.. NativeFills(clones, interner)]);

        IReadOnlyList<ClosedSlots> reach(IEnumerable<IMistType> named)
        {
            var result = new List<ClosedSlots>();
            foreach(var (closing, contract, substitution) in ConformanceAnalyzer.ReachedTypes(named, interner, concrete))
            {
                var slots = known.Find(item => ReferenceEquals(item.Closing, closing)
                    && item.Substitution.Bindings.Count == substitution.Bindings.Count
                    && substitution.Bindings.All(pair => ReferenceEquals(item.Substitution.Bindings.GetValueOrDefault(pair.Key), pair.Value)));
                if(slots is null)
                {
                    slots = new ClosedSlots(this, clones, interner, closing, contract, substitution);
                    known.Add(slots);
                }

                result.Add(slots);
            }

            return result;
        }
    }

    public bool HasDrop => hasDrop.Value;
    public ConcreteType Receiver { get; }
    public IReadOnlyList<ConformanceAnalyzer.Filler> Fillers { get; }
    public IReadOnlyList<ClosedSlots> Bases { get; }
    public IReadOnlyList<(ConformanceDeclaration Declaration, IReadOnlyList<ClosedSlots> Slots, bool Redundant)> Conformances { get; }
    public IReadOnlyList<SlotFill> Native => native.Value;

    public IEnumerable<(AbstractType Abstract, Method Slot, ConformanceAnswers.MethodAnswer Answer, SyntaxNode? At)> Methods()
    {
        foreach(var (slots, declaration) in paths)
        {
            foreach(var slot in slots.Contract.MethodsList.Where(method => !method.Modifiers.IsStatic))
            {
                if(slots.Method(slot, declaration) is { } answer)
                {
                    yield return (slots.Contract, slot, answer, declaration?.DeclarationNode ?? Receiver.DeclarationNode);
                }
            }
        }
    }

    public IEnumerable<(AbstractType Abstract, SlotFill Fill)> Properties()
    {
        foreach(var (slots, declaration) in paths)
        {
            foreach(var slot in slots.Contract.PropertiesList.Where(property => !property.Modifiers.IsStatic))
            {
                if(slots.Property(slot, declaration) is { } fill)
                {
                    yield return (slots.Contract, fill);
                }
            }

            foreach(var slot in slots.Contract.IndexersList.Where(indexer => !indexer.Modifiers.IsStatic))
            {
                if(slots.Indexer(slot) is { } fill)
                {
                    yield return (slots.Contract, fill);
                }
            }
        }
    }

    public IEnumerable<(AbstractType Abstract, PropertyAccessor Slot, PropertyAccessor Answer)> Accessors()
    {
        foreach(var (contract, fill) in Properties())
        {
            foreach(var (slot, answer) in fill.Accessors())
            {
                yield return (contract, slot, answer);
            }
        }
    }

    public IEnumerable<ClosedSlots> Through(AbstractType contract)
    {
        return combined.Where(each => ReferenceEquals(each.Contract, contract));
    }
}

internal sealed class ClosedSlots(ConformanceFills fills, CloneDerivation clones, TypeInterner interner,
    IMistType closing, AbstractType contract, TypeSubstitution substitution)
{
    private readonly ConcurrentDictionary<Method, SlotChoice<ConformanceAnswers.MethodAnswer>> methods = new(1, 1);
    private readonly ConcurrentDictionary<Property, SlotChoice<SlotFill>> properties = new(1, 1);
    private readonly ConcurrentDictionary<Indexer, SlotFill?> indexers = new(1, 1);
    private readonly ConcurrentDictionary<Method, SynthesizedAnswer?> drops = new(1, 1);

    public IMistType Closing => closing;
    public AbstractType Contract => contract;
    public TypeSubstitution Substitution => substitution;

    private IEnumerable<MemberMapping> Mappings => fills.Receiver.ConformancesList.SelectMany(declaration => declaration.Mappings);

    private SlotChoice<ConformanceAnswers.MethodAnswer> Choices(Method slot)
    {
        return methods.GetOrAdd(slot, method => ConformanceAnswers.Methods(clones, method, substitution, fills.Fillers,
            Mappings, interner, receiver: null, closing, fills.Receiver));
    }

    private SlotChoice<SlotFill> Choices(Property slot)
    {
        return properties.GetOrAdd(slot, property => ConformanceAnswers.Properties(clones, property, substitution, fills.Fillers,
            Mappings, interner, receiver: null, closing, fills.Receiver));
    }

    public ConformanceAnswers.MethodAnswer? Method(Method slot, ConformanceDeclaration? declaration)
    {
        return Choices(slot).Selected(declaration);
    }

    public bool IsAmbiguous(Method slot)
    {
        return Choices(slot).Ambiguous;
    }

    public PropertyAccessor? PossibleAccessor(Property? property, Indexer? indexer, bool setter)
    {
        var fill = property is null ? Indexer(indexer!) : Choices(property).Possible(property.DeclaringType,
            answer => (setter ? answer.Setter : answer.Getter) is not null);
        return setter ? fill?.Setter : fill?.Getter;
    }

    public MethodImplementation? PossibleMethod(Method slot)
    {
        var answer = Choices(slot).Possible(slot.DeclaringType);
        return answer is { Dispatch: SlotDispatch.Qualified } ? answer.AtDispatch()
            : (MethodImplementation?)answer ?? Drop(slot);
    }

    public bool HasDrop(Method slot)
    {
        return slot.Name == "Drop" && fills.HasDrop;
    }

    public SynthesizedAnswer? Drop(Method slot)
    {
        return !HasDrop(slot) ? null : drops.GetOrAdd(slot, method => SlotFillers.MatchesSynthesizedDrop(method, substitution, interner)
            ? new SynthesizedAnswer(fills.Receiver, substitution) : null);
    }

    public SlotFill? Property(Property slot, ConformanceDeclaration? declaration)
    {
        return Choices(slot).Selected(declaration);
    }

    public SlotFill? Indexer(Indexer slot)
    {
        return indexers.GetOrAdd(slot, indexer => ConformanceAnswers.IndexerFill(indexer, substitution, fills.Fillers, interner));
    }
}