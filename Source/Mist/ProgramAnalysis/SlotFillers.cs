using System.Runtime.CompilerServices;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed class SlotFillers
{
    private static readonly ConditionalWeakTable<CloneDerivation, SlotFillers> Programs = new();

    private readonly Dictionary<Method, List<(Method Filler, ConcreteType Type)>> answers = new(ReferenceEqualityComparer.Instance);

    private SlotFillers(CloneDerivation clones)
    {
        foreach(var type in clones.Concretes.Where(type => CloneDerivation.IsInMist(type) && OwnedTypes.IsOwnedType(type, clones)))
        {
            foreach(var (slot, filler) in Answers(clones, type))
            {
                if(!answers.TryGetValue(slot, out var known))
                {
                    answers[slot] = known = [];
                }

                if(!known.Exists(each => ReferenceEquals(each.Filler, filler) && ReferenceEquals(each.Type, type)))
                {
                    known.Add((filler, type));
                }
            }
        }
    }

    public static IReadOnlyList<(Method Filler, ConcreteType Type)> Of(Method slot, CloneDerivation clones)
    {
        return Programs.GetValue(clones, static program => new SlotFillers(program)).answers.TryGetValue(Definition(slot), out var found) ? found : [];
    }

    public static bool CanBe(IMistType receiver, ConcreteType filler, CloneDerivation clones)
    {
        return OwnedTypes.Unwrapped(receiver) switch
        {
            TypeParameter parameter => OwnedTypes.IsOwnedType(parameter, clones) && parameter.ConstraintsList.TrueForAll(constraint => Admits(constraint, filler, clones)),
            var concrete => ReceiverReachability.CanBe(filler, concrete),
        };
    }

    private static bool Admits(TypeParameterConstraint constraint, ConcreteType filler, CloneDerivation clones)
    {
        return constraint is not (KeywordConstraint or TypeConstraint)
            || (constraint is TypeConstraint typed && (filler.TypeParametersList.Count > 0 || TypeParameterOccurrences.In(typed.ConstraintType).Count > 0))
            || ConstraintAnalyzer.Satisfies(filler, constraint, interner: null, clones);
    }

    public static bool MatchesSynthesizedDrop(Method slot, TypeSubstitution substitution, TypeInterner interner)
    {
        return slot is { Name: "Drop", TypeParametersList.Count: 0 }
            && Definition(slot) is { Modifiers.IsStatic: false, DeclaringType: AbstractType } && !SlotSignatures.ReturnsOwned(slot) && SlotSignatures.SameReturnPassing(slot.Modifiers, default)
            && OptionalUnion.IsVoid(substitution.Apply(slot.ReturnType, interner))
            && ValuePack.Expand(slot.ParametersList, substitution, interner).Count == 0;
    }

    public static bool HasSynthesizedDrop(CloneDerivation clones, ConcreteType concrete)
    {
        var visited = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);
        for(var current = concrete; current is not null && visited.Add(current); current = current is StructType ? null : Base(current))
        {
            if(CloneDerivation.IsInMist(current) && DropSynthesis.Synthesizes(clones, current))
            {
                return true;
            }
        }

        return false;
    }

    private static ConcreteType? Base(ConcreteType type)
    {
        return (type.BaseType as ConstructedType)?.Definition as ConcreteType ?? type.BaseType as ConcreteType;
    }

    public static bool IsSlot(Method method)
    {
        return Definition(method) is { Body: null, Modifiers.IsStatic: false, DeclaringType: AbstractType };
    }

    public static bool IsDispatched(Method method)
    {
        return Definition(method) is { Modifiers.IsStatic: false, DeclaringType: AbstractType };
    }

    public static IEnumerable<(Method Slot, Method Filler)> Answers(CloneDerivation clones, ConcreteType type)
    {
        return Answers(clones, type, IsSlot);
    }

    public static IEnumerable<(Method Slot, Method Filler)> Answers(CloneDerivation clones, ConcreteType type, Func<Method, bool> slots)
    {
        var fillers = ConformanceAnalyzer.Fillers(type).ToList();

        foreach(var (closing, abstractType, substitution, mappings) in Conformances(type))
        {
            foreach(var slot in abstractType.MethodsList.Where(slots))
            {
                if(ConformanceAnswers.Method(clones, slot, substitution, fillers, mappings, interner: null, type, closing)?.Member is { } filler)
                {
                    yield return (slot, filler);
                }
            }
        }
    }

    private static IEnumerable<(IMistType Closing, AbstractType Abstract, TypeSubstitution Substitution, ConformanceDeclaration? Mappings)> Conformances(ConcreteType type)
    {
        var inherited = new List<IMistType>();

        foreach(var (owner, _, closing) in ConformanceAnalyzer.ReceiverChain(type))
        {
            var reached = ConformanceAnalyzer.ReachedTypes(owner.BaseAbstractTypes.Select(root => closing.Apply(root, interner: null)), interner: null, owner, closing)
                .Select(each => (each.Type, each.Abstract, each.Substitution, Mappings: (ConformanceDeclaration?)null));
            var conformed = owner.ConformancesList.SelectMany(conformance => ConformanceAnalyzer.ReachedTypes(
                    [closing.Apply(conformance.AbstractType, interner: null)], interner: null, owner, closing)
                .Select(each => (each.Type, each.Abstract, each.Substitution, Mappings: (ConformanceDeclaration?)conformance)));

            var named = new List<IMistType>();
            foreach(var (closed, abstractType, substitution, mappings) in reached.Concat(conformed))
            {
                if(!inherited.Exists(other => ContextKeys.Same(other, closed)))
                {
                    named.Add(closed);
                    yield return (closed, abstractType, substitution, mappings);
                }
            }

            inherited.AddRange(named);
        }
    }

    private static Method Definition(Method method)
    {
        return method.SourceDeclaration ?? method;
    }
}