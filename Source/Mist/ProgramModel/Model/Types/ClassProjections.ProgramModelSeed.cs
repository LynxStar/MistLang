using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Model.Types;

internal interface IClassProjectionFacts
{
    bool Undisciplined(IClassType candidate);
    OwnershipKind Mode(IClassType candidate);
    IClassType? Source(IClassType candidate);
    ITypeParameter? ClonedSlot(IClassType candidate);
    OwnershipKind? Ownership(ITypeParameter parameter);
    bool Obliged(ITypeParameter parameter);
    bool Owned(IMistType subject);
    bool OwnedValue(IClassType holder, IMistType subject);
    SubstructuralDiscipline DisciplineOf(IMistType subject);
    bool ResultCase(IClassType candidate);
    IMistType Unrefined(IMistType subject);
    IMistType Unwrapped(IMistType subject);
    bool HasUndisciplinedVariants(IClassType source);
    IClassType? Variant(IClassType source, bool undisciplined, OwnershipKind mode);
}

internal readonly struct ClassProjection(IMistType definition, IReadOnlyList<IMistType> arguments)
{
    public IMistType Definition { get; } = definition;

    public IReadOnlyList<IMistType> Arguments { get; } = arguments;
}

internal static class ClassProjections
{
    public static bool IsOrdinary(IClassType candidate, IClassProjectionFacts facts)
    {
        return facts.Undisciplined(candidate) && facts.Mode(candidate) == OwnershipKind.Unrestricted;
    }

    public static ITypeParameter? Slot(IClassType candidate, IClassProjectionFacts facts)
    {
        if(facts.ClonedSlot(candidate) is ITypeParameter cloned)
        {
            return cloned;
        }

        var parameters = candidate.TypeParameters;
        for(var i = 0; i < parameters.Count; i++)
        {
            if(facts.Ownership(parameters[i]) is not null)
            {
                return parameters[i];
            }
        }

        return null;
    }

    public static IMistType? DisciplineArgument(IMistType subject, IClassProjectionFacts facts)
    {
        if(DefinitionOf(subject) is IClassType definition && !IsOrdinary(definition, facts)
            && Slot(definition, facts) is ITypeParameter slot)
        {
            if(subject is IConstructedType construction)
            {
                if(slot.Ordinal < construction.TypeArguments.Count)
                {
                    return construction.TypeArguments[slot.Ordinal];
                }

                return null;
            }

            return slot;
        }

        return null;
    }

    public static bool IsSharedRelevant(IMistType subject, IClassProjectionFacts facts)
    {
        var definition = DefinitionOf(subject);
        if(definition is IClassType candidate)
        {
            return (facts.Mode(candidate) == OwnershipKind.Unrestricted && !facts.Undisciplined(candidate))
                || (candidate.Modifiers.Discipline == SubstructuralDiscipline.Relevant && Slot(candidate, facts) is null);
        }

        if(definition is IConcreteType concrete)
        {
            return concrete.Modifiers.Discipline == SubstructuralDiscipline.Relevant;
        }

        if(definition is ITypeParameter parameter)
        {
            return IsUnrestricted(parameter, facts)
                && !(parameter.DeclaringType is IClassType owner && facts.Undisciplined(owner));
        }

        return false;
    }

    public static ClassProjection Project(IMistType requested, IReadOnlyList<IMistType> arguments, IClassProjectionFacts facts)
    {
        var definition = Reselected(requested, arguments, facts);
        if(definition is IClassType source && Slot(source, facts) is ITypeParameter slot
            && facts.Ownership(slot) is OwnershipKind mode && mode == OwnershipKind.Owned && slot.Ordinal < arguments.Count)
        {
            return Select(source, slot.Ordinal, arguments, facts);
        }

        return new ClassProjection(definition, arguments);
    }

    private static IMistType Reselected(IMistType definition, IReadOnlyList<IMistType> arguments, IClassProjectionFacts facts)
    {
        if(definition is IClassType ordinary && IsOrdinary(ordinary, facts) && facts.Source(ordinary) is IClassType origin
            && Slot(origin, facts) is ITypeParameter slot && slot.Ordinal < arguments.Count
            && !ProjectsOrdinary(origin, arguments[slot.Ordinal], facts)
            && !IsSharedRelevant(facts.Unrefined(arguments[slot.Ordinal]), facts))
        {
            return origin;
        }

        return definition;
    }

    private static ClassProjection Select(IClassType source, int ordinal, IReadOnlyList<IMistType> arguments, IClassProjectionFacts facts)
    {
        var argument = arguments[ordinal];
        var held = argument;
        if(argument is IQualifiedType qualified)
        {
            held = qualified.ReferentType;
        }

        var undisciplined = HasUndisciplinedOwner(held, facts) && facts.HasUndisciplinedVariants(source);
        if(argument is IQualifiedType storage)
        {
            if(facts.Variant(source, undisciplined, storage.Ownership) is IClassType variant)
            {
                return new ClassProjection(variant, Replaced(arguments, ordinal, held));
            }

            if(storage.Ownership == OwnershipKind.Owned)
            {
                return new ClassProjection(source, Replaced(arguments, ordinal, held));
            }
        }

        if(facts.Variant(source, true, OwnershipKind.Unrestricted) is IClassType ordinary && ProjectsOrdinary(source, argument, facts))
        {
            return new ClassProjection(ordinary, arguments);
        }

        if(undisciplined && facts.Variant(source, true, OwnershipKind.Owned) is IClassType owner)
        {
            return new ClassProjection(owner, arguments);
        }

        if(IsSharedRelevant(facts.Unrefined(argument), facts)
            && facts.Variant(source, false, OwnershipKind.Unrestricted) is IClassType shared)
        {
            return new ClassProjection(shared, arguments);
        }

        return new ClassProjection(source, arguments);
    }

    private static bool HasUndisciplinedOwner(IMistType argument, IClassProjectionFacts facts)
    {
        var subject = facts.Unrefined(argument);
        var definition = DefinitionOf(subject);
        if(definition is IClassType candidate && facts.Undisciplined(candidate) && facts.Mode(candidate) != OwnershipKind.Unrestricted)
        {
            return true;
        }

        if(definition is IConcreteType concrete)
        {
            return concrete.Modifiers.Discipline == SubstructuralDiscipline.None && facts.Owned(subject);
        }

        if(definition is ITypeParameter parameter)
        {
            var constraints = parameter.Constraints;
            for(var i = 0; i < constraints.Count; i++)
            {
                if(constraints[i].Kind == TypeParameterConstraintKind.Owned)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool ProjectsOrdinary(IClassType source, IMistType subject, IClassProjectionFacts facts)
    {
        var argument = facts.Unwrapped(subject);
        if(argument is ITypeParameter parameter)
        {
            if(IsUnrestricted(parameter, facts) && parameter.DeclaringType is IClassType owner && IsOrdinary(owner, facts))
            {
                return true;
            }

            return facts.Ownership(parameter) is null && !facts.Obliged(parameter);
        }

        if(argument is IUnionType union)
        {
            return AllProjectOrdinary(source, union.Constituents, facts);
        }

        if(argument is ITupleType tuple)
        {
            return AllProjectOrdinary(source, tuple.ElementTypes, facts);
        }

        if(argument is IQualifiedType)
        {
            return false;
        }

        if(facts.ResultCase(source) && IsSharedRelevant(argument, facts))
        {
            return true;
        }

        if(DefinitionOf(argument) is IClassType definition && Slot(definition, facts) is not null && !IsOrdinary(definition, facts))
        {
            return false;
        }

        return facts.DisciplineOf(argument) == SubstructuralDiscipline.None && !facts.OwnedValue(source, argument);
    }

    private static bool AllProjectOrdinary(IClassType source, IReadOnlyList<IMistType> parts, IClassProjectionFacts facts)
    {
        for(var i = 0; i < parts.Count; i++)
        {
            if(!ProjectsOrdinary(source, parts[i], facts))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsUnrestricted(ITypeParameter parameter, IClassProjectionFacts facts)
    {
        return facts.Ownership(parameter) is OwnershipKind mode && mode == OwnershipKind.Unrestricted;
    }

    private static IMistType DefinitionOf(IMistType subject)
    {
        if(subject is IConstructedType closed)
        {
            return closed.Definition;
        }

        return subject;
    }

    private static IReadOnlyList<IMistType> Replaced(IReadOnlyList<IMistType> arguments, int ordinal, IMistType referent)
    {
        List<IMistType> referents = [.. arguments];
        referents[ordinal] = referent;
        return referents;
    }
}