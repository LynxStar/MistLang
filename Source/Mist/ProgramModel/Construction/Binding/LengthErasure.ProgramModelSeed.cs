using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal interface ILengthFacts
{
    IMistType NormalizedUnrefined(IMistType subject);
    IMistType Unrefined(IMistType subject);
    bool SupportsErasure(IMistType definition);
    bool IsUnknown(IMistType length);
    IMistType? OptionalInner(IMistType subject);
    IReadOnlyList<ITypeParameter>? Slots(IMistType definition);
    IMistType Unknown(IMistType domain);
    IMistType Construct(IMistType definition, IMistType element, IMistType length);
    IMistType WithVoids(IMistType unsized, IMistType optional);
    bool IsWithin(IMistType from, IMistType to);
    bool IsImplicit(IMistType from, IMistType to);
    bool ClassifiesImplicit(IMistType from, IMistType to);
}

internal interface ILengthArguments
{
    int Count { get; }
    IMistType TypeAt(int position);
}

internal static class LengthErasure
{
    public static bool HasLength(IMistType argument, ILengthFacts facts)
    {
        return facts.NormalizedUnrefined(argument) is IConstructedType array
            && array.TypeArguments.Count == 2
            && facts.SupportsErasure(array.Definition)
            && !facts.IsUnknown(array.TypeArguments[1]);
    }

    public static bool Erases(IMistType argument, IMistType parameter, ILengthFacts facts)
    {
        return HasLength(argument, facts)
            && facts.ClassifiesImplicit(facts.Unrefined(argument), facts.Unrefined(parameter));
    }

    public static IMistType? Unsized(IMistType subject, ILengthFacts facts)
    {
        var sized = facts.NormalizedUnrefined(subject);
        if(facts.OptionalInner(sized) is IMistType inner)
        {
            if(Unsized(inner, facts) is IMistType unsized)
            {
                return facts.WithVoids(unsized, sized);
            }

            return null;
        }

        if(sized is IConstructedType array && array.TypeArguments.Count == 2
            && facts.SupportsErasure(array.Definition) && !facts.IsUnknown(array.TypeArguments[1])
            && facts.Slots(array.Definition) is IReadOnlyList<ITypeParameter> slots && slots.Count == 2
            && slots[1].Domain is IMistType domain)
        {
            return facts.Construct(array.Definition, array.TypeArguments[0], facts.Unknown(domain));
        }

        return null;
    }

    public static bool IsWithin(IMistType from, IMistType to, ILengthFacts facts)
    {
        return facts.IsWithin(from, to)
            || (Unsized(from, facts) is IMistType unsized && facts.IsWithin(unsized, to));
    }

    public static bool NeedsRetry(IRankedApplicant candidate, ILengthArguments arguments, ILengthFacts facts)
    {
        for(var i = 0; i < arguments.Count; i++)
        {
            var argument = arguments.TypeAt(i);
            var target = candidate.Target(i);
            if(!facts.IsImplicit(argument, target) && Erases(argument, target, facts))
            {
                return true;
            }
        }

        return false;
    }

    public static bool DropsKeptLength(IRankedApplicant candidate, IReadOnlyList<IRankedApplicant> applicable, ILengthArguments arguments, ILengthFacts facts)
    {
        for(var i = 0; i < arguments.Count; i++)
        {
            if(HasLength(arguments.TypeAt(i), facts) && Unsized(candidate.Target(i), facts) is null)
            {
                for(var j = 0; j < applicable.Count; j++)
                {
                    if(Unsized(applicable[j].Target(i), facts) is not null)
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }
}