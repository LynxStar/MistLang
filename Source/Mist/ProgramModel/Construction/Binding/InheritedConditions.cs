using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// Whether a class or struct and one it derives from declare methods apart in their constraints
/// (method-overloading Requirement 5.3), read as the base clause closes the inherited one. The caller has found their
/// parameters alike. A flag on the declarations would not do: a call through the base type sees one method, and its
/// broken constraint is that method's to report. A default a base type takes from an abstract is likewise apart from a
/// method below that adds a constraint and fills no slot (<see cref="ApartFromDefault"/>), so it answers what the method refuses.
/// </summary>
internal static class InheritedConditions
{
    public static bool SetApart(IOverload left, IOverload right)
    {
        return left is Method { DeclarationNode: not null, DeclaringType: ConcreteType mine } first
            && right is Method { DeclarationNode: not null, DeclaringType: ConcreteType theirs } second
            && !ReferenceEquals(mine, theirs)
            && (HasConditions(first) || HasConditions(second))
            && (Differ(first, mine, second, theirs) || Differ(second, theirs, first, mine));
    }

    public static bool ApartFromDefault(IOverload left, IOverload right)
    {
        return BesideDefault(left, right) || BesideDefault(right, left);
    }

    private static bool BesideDefault(IOverload own, IOverload inherited)
    {
        return own is Method { DeclarationNode: not null, Modifiers.IsStatic: false, DeclaringType: ConcreteType derived } method
            && inherited is Method { DeclarationNode: not null, Modifiers.IsStatic: false, Body: not null, DeclaringType: AbstractType owner } slot
            && HasConditions(method) && !Lists(derived, TypeSubstitution.Empty, owner).Any()
            && ConformanceAnalyzer.ReceiverChain(derived).Skip(1).SelectMany(link => Lists(link.Type, link.Substitution, owner))
                .Any(closing => !OverloadSignature.Conditions(method, TypeSubstitution.Empty).SequenceEqual(OverloadSignature.Conditions(slot, closing)));
    }

    private static IEnumerable<TypeSubstitution> Lists(ConcreteType type, TypeSubstitution chain, AbstractType owner)
    {
        return ConformanceAnalyzer.ReachedTypes(TypeSlots.Reached(type), interner: null, type, chain)
            .Where(reached => ReferenceEquals(reached.Abstract, owner)).Select(reached => reached.Substitution);
    }

    public static bool SetApart<T>(IReadOnlyList<T> candidates)
        where T : class, IOverload
    {
        return candidates.Index().Any(later => candidates.Take(later.Index).Any(earlier => SetApart(earlier, later.Item) || ApartFromDefault(earlier, later.Item)));
    }

    private static bool HasConditions(Method method)
    {
        return method.EnclosingConditions.Count > 0 || method.TypeParametersList.Exists(parameter => parameter.ConstraintsList.Count > 0);
    }

    private static bool Differ(Method later, ConcreteType derived, Method earlier, ConcreteType ancestor)
    {
        return ConformanceAnalyzer.ReceiverChain(derived).Skip(1).Where(link => ReferenceEquals(link.Type, ancestor))
            .Any(link => !OverloadSignature.Conditions(later, TypeSubstitution.Empty).SequenceEqual(OverloadSignature.Conditions(earlier, link.Substitution)));
    }
}