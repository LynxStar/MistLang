using System.Runtime.CompilerServices;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The members of the program's Owned_Types that answer each abstract slot. Generic code calls a slot on a value of a
/// type parameter constrained <c>owned</c>, <c>linear</c> or <c>affine</c>, and the whole program is compiled at once, so
/// those members are every body such a call can run (ownership-v3 Requirement 5.1). A slot with a default implementation is
/// not one: 2.3 refuses its call on an Owned_Value, so no such call reaches a filler. Fillers on ordinary types never meet an
/// Owned_Value (2.2), so they are not counted. A call counts only the
/// fillers its receiver can be: those that satisfy a type parameter's discipline and closed constraints, or the receiver's own
/// type, never an abstract one; and one that may change a struct in place needs writable storage, as the struct's own member
/// does (<see cref="StructReceivers"/>).
/// </summary>
internal sealed class SlotFillers
{
    private static readonly ConditionalWeakTable<CloneDerivation, SlotFillers> Programs = new();

    private readonly Dictionary<Method, List<(Method Filler, ConcreteType Type)>> answers = new(ReferenceEqualityComparer.Instance);

    private SlotFillers(CloneDerivation clones)
    {
        foreach(var type in clones.Concretes.Where(type => CloneDerivation.IsInMist(type) && OwnedTypes.IsOwnedType(type, clones)))
        {
            foreach(var (slot, filler) in Answers(type))
            {
                if(!answers.TryGetValue(slot, out var known))
                {
                    answers[slot] = known = [];
                }

                if(!known.Exists(each => ReferenceEquals(each.Filler, filler)))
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
            ConstructedType { Definition: ConcreteType definition } => Derives(filler, definition),
            ConcreteType concrete => Derives(filler, concrete),
            _ => false,
        };
    }

    public static bool ChangesInPlace(Method slot, IMistType receiver, ThisTiers tiers, CloneDerivation clones)
    {
        return IsSlot(slot) && OwnedTypes.Unwrapped(receiver) is TypeParameter parameter
            && !parameter.ConstraintsList.Exists(constraint => constraint is KeywordConstraint { Kind: TypeParameterConstraintKind.Class })
            && Of(slot, clones).Any(each => each.Type is StructType && CanBe(receiver, each.Type, clones) && tiers.Required(each.Filler) == ThisTier.Borrowed);
    }

    private static bool Admits(TypeParameterConstraint constraint, ConcreteType filler, CloneDerivation clones)
    {
        return constraint is not (KeywordConstraint or TypeConstraint)
            || (constraint is TypeConstraint typed && (filler.TypeParametersList.Count > 0 || TypeParameterOccurrences.In(typed.ConstraintType).Count > 0))
            || ConstraintAnalyzer.Satisfies(filler, constraint, interner: null, clones);
    }

    private static bool Derives(ConcreteType filler, ConcreteType type)
    {
        var current = filler;
        while(current is not null && !ReferenceEquals(current, type))
        {
            current = (current.BaseType as ConstructedType)?.Definition as ConcreteType ?? current.BaseType as ConcreteType;
        }

        return current is not null;
    }

    public static bool IsSlot(Method method)
    {
        return Definition(method) is { Body: null, Modifiers.IsStatic: false, DeclaringType: AbstractType };
    }

    public static IEnumerable<(Method Slot, Method Filler)> Answers(ConcreteType type)
    {
        var fillers = ConformanceAnalyzer.Fillers(type).ToList();
        var conformed = type.ConformancesList.SelectMany(conformance => ConformanceAnalyzer.Reached([conformance.AbstractType], interner: null, type)
            .Select(each => (each.Abstract, each.Substitution, Mappings: (ConformanceDeclaration?)conformance)));
        var reached = ConformanceAnalyzer.Reached(type.BaseAbstractTypes, interner: null, type)
            .Select(each => (each.Abstract, each.Substitution, Mappings: (ConformanceDeclaration?)null));

        foreach(var (abstractType, substitution, mappings) in reached.Concat(conformed))
        {
            foreach(var slot in abstractType.MethodsList.Where(IsSlot))
            {
                if(ConformanceAnswers.Method(slot, substitution, fillers, mappings, interner: null)?.Member is { } filler)
                {
                    yield return (slot, filler);
                }
            }
        }
    }

    private static Method Definition(Method method)
    {
        return method.SourceDeclaration ?? method;
    }
}