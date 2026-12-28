using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal static class ConformanceAnswers
{
    public static bool FillsSlot(CloneDerivation clones, IMistType receiver, Method member, IReadOnlyList<ConformanceAnalyzer.Filler>? fillers = null)
    {
        member = member.SourceDeclaration ?? member;
        if(member is not { Modifiers: { Accessibility: Accessibility.Public, IsStatic: false }, ImplementedClosing: null, DeclaringType: ConcreteType })
        {
            return false;
        }

        fillers ??= ConformanceAnalyzer.Fillers(receiver).ToList();

        return QualifiedAnswers.Reached(receiver).Any(reached => reached.Abstract.MethodsList.Exists(slot =>
            slot.Name == member.Name && !slot.Modifiers.IsStatic
            && ReferenceEquals(member, Method(clones, slot, reached.Substitution, fillers, reached.Conformance,
                interner: null, receiver: receiver, closing: reached.Closing)?.Member)));
    }

    public static MethodAnswer? Method(CloneDerivation clones,
        Method slot, TypeSubstitution substitution, IReadOnlyList<ConformanceAnalyzer.Filler> fillers,
        ConformanceDeclaration? mappings, TypeInterner? interner, IMistType? receiver = null, IMistType? closing = null, ConcreteType? conformer = null)
    {
        return Methods(clones, slot, substitution, fillers, mappings?.Mappings ?? [], interner, receiver, closing, conformer).Selected(mappings);
    }

    internal static SlotChoice<MethodAnswer> Methods(CloneDerivation clones, Method slot, TypeSubstitution substitution,
        IReadOnlyList<ConformanceAnalyzer.Filler> fillers, IEnumerable<MemberMapping> mappings, TypeInterner? interner,
        IMistType? receiver, IMistType? closing, ConcreteType? conformer)
    {
        var qualifying = conformer ?? receiver;
        var qualified = closing is not null && qualifying is not null
            ? QualifiedAnswers.Method(clones, qualifying, closing, slot, substitution, interner) : null;

        return new SlotChoice<MethodAnswer>(
            qualified is null ? null : answer(qualified, TypeSubstitution.Empty, SlotDispatch.Qualified), mappings, mapped, ordinary);

        MethodAnswer answer(Method member, TypeSubstitution source, SlotDispatch dispatch = SlotDispatch.Instance)
        {
            return new MethodAnswer(member, source, SlotSignatures.Closing(slot, member, substitution),
                member.IsDerivedClone ? SlotDispatch.DerivedClone : dispatch,
                conformer is not null && member.ImplementedClosing is not null ? SourceClosing(member, [], conformer) : null);
        }

        MethodAnswer? mapped(MemberMapping mapping)
        {
            if(mapping is MethodMapping method && method.TargetName == slot.Name)
            {
                var source = SourceClosing(method.Source, fillers, receiver);
                if(SlotSignatures.Answers(clones, slot, method.Source, substitution, source, interner))
                {
                    return answer(method.Source, source, SlotDispatch.Mapped);
                }
            }

            return null;
        }

        (MethodAnswer? Selected, MethodAnswer? First) ordinary()
        {
            MethodAnswer? first = null;
            foreach(var nearest in SlotSignatures.ExactFirst(fillers, slot, substitution, interner))
            {
                if(!Matches(clones, slot, nearest, substitution, interner))
                {
                    continue;
                }

                first ??= answer(nearest.Method!, nearest.Substitution);
                if(AddsOverload(slot, nearest.Method!, substitution, nearest.Substitution, qualifying ?? nearest.Receiver))
                {
                    continue;
                }

                var filler = Kept(clones, slot, nearest, substitution, fillers, interner, qualifying);
                if(filler.Method!.ConstraintOverloadName is not null)
                {
                    if(Admitted(clones, slot, filler.Method, substitution, fillers, interner).ToList() is not [var winner])
                    {
                        return (null, first);
                    }

                    filler = winner;
                }

                return (ReferenceEquals(first.Member, filler.Method) && ReferenceEquals(first.Source, filler.Substitution)
                    ? first : answer(filler.Method!, filler.Substitution), first);
            }

            return (null, first);
        }
    }

    public static bool IsAmbiguous(CloneDerivation clones,
        Method slot, TypeSubstitution substitution, IReadOnlyList<ConformanceAnalyzer.Filler> fillers, TypeInterner? interner)
    {
        var nearest = SlotSignatures.ExactFirst(fillers, slot, substitution, interner).FirstOrDefault(filler => Answers(clones, slot, filler, substitution, interner));
        var first = nearest is null ? null : Kept(clones, slot, nearest, substitution, fillers, interner);

        return first?.Method is { ConstraintOverloadName: not null } overload && Admitted(clones, slot, overload, substitution, fillers, interner).Skip(1).Any();
    }

    public static ConformanceAnalyzer.Filler? Forwarded(CloneDerivation clones, Method slot, TypeSubstitution substitution, IReadOnlyList<ConformanceAnalyzer.Filler> fillers)
    {
        var nearest = fillers.FirstOrDefault(filler => Answers(clones, slot, filler, substitution, interner: null));
        var first = nearest is null ? null : Kept(clones, slot, nearest, substitution, fillers, interner: null);

        return first?.Method is { ConstraintOverloadName: not null } overload
            ? Admitted(clones, slot, overload, substitution, fillers, interner: null).FirstOrDefault()
            : first;
    }

    /// <summary>
    /// Whether <paramref name="member"/> is a new overload beside a default its type inherits (method-overloading 5.3): it
    /// requires more than the slot promises, and only an ancestor of its type lists the abstract. A type that lists the
    /// abstract itself, or again below the member, has the member judged as its answer.
    /// </summary>
    public static bool AddsOverload(Method slot, Method member, TypeSubstitution substitution, TypeSubstitution source, IMistType? receiver)
    {
        if(slot is not { Body: not null, TypeParametersList.Count: > 0, DeclaringType: AbstractType owner }
            || member is not { ConstraintOverloadName: null, ImplementedClosing: null, DeclarationNode: { } at, DeclaringType: ConcreteType { BaseType: not null } declaring }
            || !member.TypeParametersList.Exists(parameter => parameter.ConstraintsList.Count > 0))
        {
            return false;
        }

        var nearer = ConformanceAnalyzer.ReceiverChain(receiver ?? declaring).Select(link => link.Type).TakeWhile(type => !ReferenceEquals(type, declaring));

        return !nearer.Append(declaring).Any(lists) && ConformanceAnalyzer.ReceiverChain(declaring).Skip(1).Any(link => lists(link.Type))
            && SlotSignatures.Strengthened(slot, member, substitution, source, at, new()).Any();

        bool lists(ConcreteType type)
        {
            return AbstractInheritance.Reached(TypeSlots.Reached(type), interner: null).Any(reached => ReferenceEquals(reached.Definition, owner));
        }
    }

    private static IEnumerable<ConformanceAnalyzer.Filler> Admitted(CloneDerivation clones,
        Method slot, Method overload, TypeSubstitution substitution, IReadOnlyList<ConformanceAnalyzer.Filler> fillers, TypeInterner? interner)
    {
        return fillers.Where(other => other.Method is { ConstraintOverloadName: not null } candidate && candidate.Name == overload.Name
            && ReferenceEquals(candidate.DeclaringType, overload.DeclaringType)
            && SlotSignatures.Answers(clones, slot, candidate, substitution, other.Substitution, interner)
            && Admits(slot, other, substitution, interner));
    }

    /// <summary>
    /// The filler that keeps the slot where overloads on one base chain are apart only in their constraints
    /// (method-overloading Requirement 5.3). C# keeps a base class's implementation until a derived class lists the
    /// interface again, so an overload declared below the nearest type that lists the abstract adds a method and fills nothing.
    /// </summary>
    private static ConformanceAnalyzer.Filler Kept(CloneDerivation clones,
        Method slot, ConformanceAnalyzer.Filler nearest, TypeSubstitution substitution, IReadOnlyList<ConformanceAnalyzer.Filler> fillers, TypeInterner? interner,
        IMistType? receiver = null)
    {
        var declared = nearest.Method!;
        if(!fillers.Any(other => other.Method is { } candidate && candidate.Name == slot.Name
            && InheritedConditions.SetApart(declared, candidate) && Answers(clones, slot, other, substitution, interner, receiver)))
        {
            return nearest;
        }

        var chain = ConformanceAnalyzer.ReceiverChain(nearest.Receiver ?? declared.DeclaringType!).ToList();
        var listed = chain.ConvertAll(link => AbstractInheritance.Reached(TypeSlots.Reached(link.Type), interner: null)
            .Where(reached => ReferenceEquals(reached.Definition, slot.DeclaringType)).ToList());
        var lister = listed.Index().Where(each => each.Item.Exists(reached => closes(reached.Substitution, chain[each.Index].Substitution)))
            .Select(each => each.Index).FirstOrDefault(listed.FindIndex(each => each.Count > 0));
        var eligible = fillers.Where(other => Answers(clones, slot, other, substitution, interner, receiver)
            && (ReferenceEquals(other.Method!.DeclaringType, declared.DeclaringType) || InheritedConditions.SetApart(declared, other.Method))
            && chain.FindIndex(link => ReferenceEquals(link.Type, other.Method.DeclaringType)) >= lister).ToList();

        return eligible.Find(other => Admits(slot, other, substitution, interner)) ?? eligible.FirstOrDefault() ?? nearest;

        bool closes(TypeSubstitution reached, TypeSubstitution link)
        {
            return ((AbstractType)slot.DeclaringType!).TypeParametersList.TrueForAll(parameter => ContextKeys.Same(
                link.Apply(reached.Apply(parameter, interner: null), interner: null), substitution.Apply(parameter, interner: null)));
        }
    }

    public static bool LeavesToInherited(CloneDerivation clones, Method slot, Method own, TypeSubstitution substitution, TypeSubstitution chain,
        IEnumerable<(ConcreteType Type, TypeSubstitution Chain)> inherited, TypeInterner? interner)
    {
        return !Admits(slot, new ConformanceAnalyzer.Filler(own, null, null, chain), substitution, interner)
            && inherited.Any(link => link.Type.MethodsList.Exists(candidate =>
                candidate is { ImplementedClosing: null, Modifiers: { IsStatic: false, Accessibility: Accessibility.Public } }
                && new ConformanceAnalyzer.Filler(candidate, null, null, link.Chain) is var filler
                && InheritedConditions.SetApart(own, candidate) && Answers(clones, slot, filler, substitution, interner) && Admits(slot, filler, substitution, interner)));
    }

    private static bool Answers(CloneDerivation clones,
        Method slot, ConformanceAnalyzer.Filler filler, TypeSubstitution substitution, TypeInterner? interner, IMistType? receiver = null)
    {
        return Matches(clones, slot, filler, substitution, interner)
            && !AddsOverload(slot, filler.Method!, substitution, filler.Substitution, receiver ?? filler.Receiver);
    }

    private static bool Matches(CloneDerivation clones, Method slot, ConformanceAnalyzer.Filler filler,
        TypeSubstitution substitution, TypeInterner? interner)
    {
        return filler.Method is { } method && method.Name == slot.Name
            && SlotSignatures.Answers(clones, slot, method, substitution, filler.Substitution, interner);
    }

    private static bool Admits(Method slot, ConformanceAnalyzer.Filler filler, TypeSubstitution substitution, TypeInterner? interner)
    {
        return filler.Method is not { DeclarationNode: { } at } method
            || !SlotSignatures.Strengthened(slot, method, substitution, filler.Substitution, at, interner ?? new()).Any();
    }

    public static PropertyAnswer? Property(CloneDerivation clones,
        Property slot, TypeSubstitution substitution, IReadOnlyList<ConformanceAnalyzer.Filler> fillers,
        ConformanceDeclaration? mappings, TypeInterner? interner, ConcreteType? conformer = null, IMistType? closing = null, IMistType? receiver = null)
    {
        var fill = Properties(clones, slot, substitution, fillers, mappings?.Mappings ?? [], interner, receiver, closing, conformer ?? receiver).Selected(mappings);
        if(fill?.Filler.Member is not Property member)
        {
            return null;
        }

        var source = fill.Dispatch == SlotDispatch.Qualified ? SourceClosing(member, fillers, receiver) : fill.Source;
        return new PropertyAnswer(member, source, fill.Target);
    }

    internal static SlotChoice<SlotFill> Properties(CloneDerivation clones, Property slot, TypeSubstitution substitution,
        IReadOnlyList<ConformanceAnalyzer.Filler> fillers, IEnumerable<MemberMapping> mappings, TypeInterner? interner,
        IMistType? receiver, IMistType? closing, IMistType? qualifying)
    {
        var qualified = closing is not null && qualifying is not null
            ? QualifiedAnswers.Property(clones, qualifying, closing, slot, substitution, interner) : null;
        return new SlotChoice<SlotFill>(qualified is null ? null : new SlotFill(new(slot), new(qualified),
            SourceClosing(qualified, fillers, qualifying), substitution, SlotDispatch.Qualified), mappings, mapped, ordinary);

        SlotFill? mapped(MemberMapping mapping)
        {
            return mapping is PropertyMapping property && property.TargetName == slot.Name
                ? match(property.Source, SourceClosing(property.Source, fillers, receiver), SlotDispatch.Mapped) : null;
        }

        (SlotFill?, SlotFill?) ordinary()
        {
            foreach(var filler in fillers)
            {
                if(filler.Property is { } property && property.Name == slot.Name
                    && match(property, filler.Substitution, SlotDispatch.Instance) is { } fill)
                {
                    return (fill, fill);
                }
            }

            return (null, null);
        }

        SlotFill? match(Property member, TypeSubstitution source, SlotDispatch dispatch)
        {
            return SlotSignatures.Agree(substitution.Apply(slot.Type, interner), source.Apply(member.Type, interner))
                ? new SlotFill(new(slot), new(member), source, substitution, dispatch) : null;
        }
    }

    public static Indexer? Indexer(
        Indexer slot, TypeSubstitution substitution, IReadOnlyList<ConformanceAnalyzer.Filler> fillers, TypeInterner? interner)
    {
        return IndexerFill(slot, substitution, fillers, interner)?.Filler.Member as Indexer;
    }

    internal static SlotFill? IndexerFill(Indexer slot, TypeSubstitution substitution, IReadOnlyList<ConformanceAnalyzer.Filler> fillers, TypeInterner? interner)
    {
        var selected = fillers.FirstOrDefault(filler => filler.Indexer is { } indexer
            && SlotSignatures.Answers(slot, indexer, substitution, filler.Substitution, interner));
        return selected is null ? null : new SlotFill(new(slot), new(selected.Indexer!), selected.Substitution, substitution, SlotDispatch.Instance);
    }

    /// <summary>
    /// The mapping that answers <paramref name="slot"/> where a class reaches the abstract again: the nearest class
    /// on the base chain answers, by its mapping before its own member, because that is how C# finds an
    /// implementation. A mapping on a base of the class declaring <paramref name="answer"/> therefore yields to it.
    /// </summary>
    public static MethodMapping? Mapped(
        IMistType receiver, IMistType closing, Method slot, TypeSubstitution substitution, Method answer, TypeInterner? interner)
    {
        var signature = OverloadSignature.Of(slot, substitution, interner);
        return Mappings<MethodMapping>(receiver, closing, slot.Name, answer.DeclaringType)
            .FirstOrDefault(mapping => OverloadSignature.Of(mapping.Target, substitution, interner) == signature);
    }

    public static PropertyMapping? Mapped(IMistType receiver, IMistType closing, Property slot, Property answer)
    {
        return Mappings<PropertyMapping>(receiver, closing, slot.Name, answer.DeclaringType).FirstOrDefault();
    }

    private static IEnumerable<T> Mappings<T>(IMistType receiver, IMistType closing, string slot, MemberType? last) where T : MemberMapping
    {
        foreach(var (owner, _, _) in ConformanceAnalyzer.ReceiverChain(receiver))
        {
            foreach(var mapping in owner.ConformancesList.SelectMany(conformance => conformance.Mappings).OfType<T>())
            {
                if(mapping.TargetName == slot && ContextKeys.Same(mapping.Declarer, closing))
                {
                    yield return mapping;
                }
            }

            if(ReferenceEquals(owner, last))
            {
                yield break;
            }
        }
    }

    /// <summary>
    /// Whether the slot's `set` is implemented by something other than <paramref name="answer"/>, whose own accessor is
    /// `init`. C# matches each accessor on its own, so a mapping or a referenced type's native implementation on the
    /// base chain still supplies it, and so does a referenced interface's default. A struct has no C# base to supply
    /// one, but it redeclares an inherited `init` property with a setter its own mapping can write. A qualified member
    /// is judged where it is declared.
    /// </summary>
    public static bool SetsElsewhere(ConcreteType conformer, IMistType closing, SlotMember slot, Property? answer, ConformanceDeclaration? mappings)
    {
        if(answer is not null)
        {
            var inherited = !ReferenceEquals(answer.DeclaringType, conformer);
            if(answer.ImplementedClosing is not null)
            {
                return inherited;
            }

            if(mappings?.Mappings.OfType<PropertyMapping>().Any(mapping => mapping.TargetName == slot.Name && ReferenceEquals(mapping.Source, answer)) == true)
            {
                return inherited && conformer is StructType { IsReadonly: false };
            }
        }

        var chain = ConformanceAnalyzer.ReceiverChain(conformer)
            .Where(link => conformer is ClassType || ReferenceEquals(link.Type, conformer));
        return chain.Any(link => link.Type.Assembly.Kind == MistAssemblyKind.Ambient && QualifiedAnswers.Lists(link.Type, link.Substitution, closing))
            || (answer is not null && chain.Any(link => link.Type.ConformancesList.SelectMany(conformance => conformance.Mappings).OfType<PropertyMapping>()
                .Any(mapping => mapping.TargetName == slot.Name && ContextKeys.Same(link.Substitution.Apply(mapping.Declarer, interner: null), closing))))
            || NativeDefaults.Sets(slot, closing, QualifiedAnswers.Reached(conformer).Select(each => (each.Abstract, each.Substitution)));
    }

    public static TypeSubstitution SourceClosing(object member, IReadOnlyList<ConformanceAnalyzer.Filler> fillers, IMistType? receiver = null)
    {
        var declaring = member switch { Method method => method.DeclaringType, Property property => property.DeclaringType, _ => null };
        return fillers.FirstOrDefault(filler => ReferenceEquals(filler.Method, member) || ReferenceEquals(filler.Property, member)
            || ReferenceEquals(filler.Indexer, member))?.Substitution
            ?? (receiver is not null && declaring is not null
                ? ConformanceAnalyzer.ReceiverChain(receiver).FirstOrDefault(entry => ReferenceEquals(entry.Type, declaring)).Substitution
                : null)
            ?? TypeSubstitution.Empty;
    }

    internal sealed record MethodAnswer(Method Member, TypeSubstitution Source, TypeSubstitution Target, SlotDispatch Dispatch, TypeSubstitution? QualifiedSource)
        : MethodImplementation(Target, Dispatch)
    {
        public MethodAnswer AtDispatch()
        {
            return QualifiedSource is null ? this : new MethodAnswer(Member, QualifiedSource, Target, Dispatch, null);
        }
    }

    internal sealed record PropertyAnswer(Property Member, TypeSubstitution Source, TypeSubstitution Target);
}