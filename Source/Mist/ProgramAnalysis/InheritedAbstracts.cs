using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The abstracts a derived struct answers through its ancestors. Its C# struct inherits no interface and has to list
/// each one itself, which C# refuses where the struct cannot name the closing or what fills its type slots, and where
/// the closing may become the same interface as one already listed. Such a closing is withheld: emission leaves it
/// out, and Stage 5 refuses a use of the struct as it (<see cref="Assignability.Boxing"/>). The struct's own list is
/// taken as written, then each ancestor's, nearest first; what a withheld closing inherits is judged by itself.
/// A protected member of a struct counts as private, which is what C# makes of it. A value slot is emitted as a type
/// argument or not at all, so two closings are compared both with it and without it.
/// </summary>
internal static class InheritedAbstracts
{
    internal sealed record Inherited(IMistType Closing, ConformanceDeclaration? Conformance);

    public static IReadOnlyList<Inherited> Of(StructType derived)
    {
        return [.. ConformanceAnalyzer.ReceiverChain(derived).Skip(1).SelectMany(link => link.Type.BaseAbstractTypes
            .Where(declared => !ReferenceEquals(declared, link.Type.DerivedCloneConformance))
            .Select(declared => new Inherited(link.Substitution.Apply(declared, interner: null), null))
            .Concat(link.Type.ConformancesList.Select(conformance =>
                new Inherited(link.Substitution.Apply(conformance.AbstractType, interner: null), conformance))))];
    }

    public static IReadOnlyList<Inherited> HeldBy(StructType derived)
    {
        return Judge(derived).Held;
    }

    public static bool Holds(MemberType type, IMistType closing)
    {
        return type is not StructType { BaseType: not null } derived || !Judge(derived).Withheld.Exists(each => ContextKeys.Same(each, closing));
    }

    public static bool Withholds(IMistType from, IMistType to, bool toOpen = false)
    {
        var source = ConversionRelation.Unrefined(ConversionClassifier.Normalized(from, interner: null));
        var target = ConversionRelation.Unrefined(ConversionClassifier.Normalized(to, interner: null));
        if(source is ITupleType given && target is ITupleType taken)
        {
            return given.ElementTypes.Count == taken.ElementTypes.Count
                && given.ElementTypes.Zip(taken.ElementTypes).Any(pair => Withholds(pair.First, pair.Second, toOpen));
        }

        var receiver = source as ConstructedType;
        if((receiver?.Definition ?? source) is not StructType { BaseType: not null } derived)
        {
            return false;
        }

        if(target is UnionType union)
        {
            var reached = union.Constituents.Where(each => ConversionRelation.IsWithinAsItself(source, each)).ToList();
            return reached.Count > 0 && reached.TrueForAll(each => Withholds(source, each, toOpen));
        }

        if((target is ConstructedType closing ? closing.Definition : target) is not AbstractType)
        {
            return false;
        }

        var (_, listed, withheld) = Judge(derived);
        var closed = TypeSubstitution.ForReceiver(receiver);
        return names(withheld) && !names(listed);

        bool names(List<IMistType> closings)
        {
            return closings.Select(each => closed.Apply(each, interner: null))
                .Any(each => ContextKeys.Same(each, target) || (toOpen && MayCoincide(each, target)));
        }
    }

    private static (List<Inherited> Held, List<IMistType> Listed, List<IMistType> Withheld) Judge(StructType derived)
    {
        var held = new List<Inherited>();
        var listed = Reached(TypeSlots.Reached(derived));
        var withheld = new List<IMistType>();

        foreach(var (closing, conformance) in Of(derived))
        {
            if(admit(closing, conformance) || conformance is not null)
            {
                continue;
            }

            foreach(var inherited in Reached([closing]).Skip(1).Where(each => !listed.Exists(other => ContextKeys.Same(each, other))))
            {
                _ = admit(inherited, null);
            }
        }

        _ = withheld.RemoveAll(each => listed.Exists(other => ContextKeys.Same(each, other)));
        return (held, listed, withheld);

        bool admit(IMistType closing, ConformanceDeclaration? conformance)
        {
            var reached = Reached([closing]);
            var admitted = CanName(derived, closing) && !reached.Exists(each => listed.Exists(other => MayCoincide(each, other)));
            (admitted ? listed : withheld).AddRange(reached);
            if(admitted)
            {
                held.Add(new Inherited(closing, conformance));
            }

            return admitted;
        }
    }

    private static List<IMistType> Reached(IEnumerable<IMistType> roots)
    {
        return [.. AbstractInheritance.Reached(roots, interner: null).Select(each => each.Type)];
    }

    private static bool CanName(StructType derived, IMistType closing)
    {
        return IsNameable(derived, closing) && AbstractInheritance.Reached([closing], interner: null)
            .SelectMany(each => each.Definition.TypeSlotsList).Where(slot => slot.TypeParametersList.Count == 0)
            .All(slot => TypeSlots.Filler(slot, derived) is not { } filler || IsNameable(derived, filler));
    }

    private static bool IsNameable(StructType derived, IMistType type)
    {
        if(type is TypeAlias { AliasedType: { } aliased })
        {
            return IsNameable(derived, aliased);
        }

        for(var current = type as DeclaredType; current is not null; current = current.DeclaringType as DeclaredType)
        {
            if(current.DeclaringType is { } owner && Declarations.ModifiersOf(current)?.Accessibility is (Accessibility.Private or Accessibility.Protected) and var access
                && !MemberAccess.Admits(derived, derived.Assembly, owner is StructType ? Accessibility.Private : access, owner))
            {
                return false;
            }
        }

        return Parts(type).Concat(type is ConstructedType { Enclosing: { } enclosing } ? [enclosing] : []).All(part => IsNameable(derived, part));
    }

    internal static bool MayCoincide(IMistType left, IMistType right)
    {
        if(left is not ConstructedType { Definition: AbstractType definition } first || right is not ConstructedType second
            || !ReferenceEquals(definition, second.Definition) || first.TypeArguments.Count != second.TypeArguments.Count)
        {
            return false;
        }

        var pairs = first.TypeArguments.Zip(second.TypeArguments).ToList();
        return UnifyApart(pairs)
            || UnifyApart([.. pairs.Where((_, ordinal) => definition.TypeParametersList.ElementAtOrDefault(ordinal) is not { IsDependent: true })]);
    }

    internal static bool UnifyApart(List<(IMistType First, IMistType Second)> pairs)
    {
        var bound = new Dictionary<TypeParameter, IMistType>(ReferenceEqualityComparer.Instance);
        return !pairs.TrueForAll(pair => ContextKeys.Same(pair.First, pair.Second)) && pairs.TrueForAll(pair => Unify(pair.First, pair.Second, bound));
    }

    private static bool Unify(IMistType left, IMistType right, Dictionary<TypeParameter, IMistType> bound)
    {
        (left, right) = (Resolved(left, bound), Resolved(right, bound));
        if(ContextKeys.Same(left, right))
        {
            return true;
        }

        if(left is TypeParameter || right is TypeParameter)
        {
            var (parameter, argument) = left is TypeParameter own ? (own, right) : ((TypeParameter)right, left);
            return !Mentions(argument, parameter, bound) && bound.TryAdd(parameter, argument);
        }

        if(left is LiftedType { Value: not TypePackValue })
        {
            return false;
        }

        var (first, second) = (Parts(left).ToList(), Parts(right).ToList());
        return first.Count > 0 && first.Count == second.Count && left.GetType() == right.GetType()
            && first.Zip(second).All(pair => Unify(pair.First, pair.Second, bound));
    }

    private static IMistType Resolved(IMistType type, Dictionary<TypeParameter, IMistType> bound)
    {
        type = type switch
        {
            TypeAlias { AliasedType: { } aliased } => aliased,
            RefinedType refined => refined.BaseType,
            INamedTupleType named => named.Underlying,
            _ => OptionalUnion.InnerType(type) ?? type,
        } is var plain && !ReferenceEquals(plain, type) ? Resolved(plain, bound) : type;
        return type is TypeParameter parameter && bound.TryGetValue(parameter, out var argument) ? Resolved(argument, bound) : type;
    }

    private static bool Mentions(IMistType type, TypeParameter parameter, Dictionary<TypeParameter, IMistType> bound)
    {
        type = Resolved(type, bound);
        return ReferenceEquals(type, parameter) || Parts(type).Any(part => Mentions(part, parameter, bound));
    }

    private static IEnumerable<IMistType> Parts(IMistType type)
    {
        return type is LiftedType { Value: TypePackValue pack } ? pack.Elements : Declarations.Parts(type);
    }
}