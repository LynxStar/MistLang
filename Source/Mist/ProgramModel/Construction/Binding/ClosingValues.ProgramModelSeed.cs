using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal interface IMemberClosing
{
    IMistType ArgumentOf(ITypeParameter slot);
}

internal interface IClosingFacts : ISlotFacts
{
    IMistType Unwrapped(IMistType subject);
    bool IsSpan(IMistType definition);
    ITypeParameter? ProjectedSlot(IProperty property);
    bool HasBackingStorage(IProperty property);
    IMemberClosing ClosingAt(IMistType subject, LookupResult member);
}

internal enum ValueGap
{
    Refinement,
    Unspecified,
    Creation,
    UnknownStorage,
}

internal readonly struct UnfilledSlot
{
    public ITypeParameter Parameter { get; }
    public IMistType Argument { get; }

    public UnfilledSlot(ITypeParameter parameter, IMistType argument)
    {
        Parameter = parameter;
        Argument = argument;
    }
}

internal sealed class ClosingRefusal
{
    public ITypeParameter Parameter { get; }
    public string? Member { get; }

    public ClosingRefusal(ITypeParameter parameter, string? member)
    {
        Parameter = parameter;
        Member = member;
    }
}

internal static class ClosingValues
{
    public static UnfilledSlot? Find(IMistType? subject, ValueGap gap, IClosingFacts facts, ITypeReading reading)
    {
        if(subject is { } written)
        {
            var current = facts.Unwrapped(written) as IConstructedType;
            while(current is { } closing)
            {
                var parameters = reading.TypeParametersOf(closing.Definition);
                for(var i = 0; i < parameters.Count; i++)
                {
                    var parameter = parameters[i];
                    if(RefinementDomains.HoldsOneValue(parameter, facts) && parameter.Ordinal < closing.TypeArguments.Count)
                    {
                        var argument = closing.TypeArguments[parameter.Ordinal];
                        if(Leaves(argument, gap, closing.Definition, facts, reading))
                        {
                            return new UnfilledSlot(parameter, argument);
                        }
                    }
                }

                current = closing.Enclosing;
            }
        }

        return null;
    }

    private static bool Leaves(IMistType argument, ValueGap gap, IMistType definition, IClosingFacts facts, ITypeReading reading)
    {
        var form = reading.FormOf(argument);
        if(form == TypeForm.Refinement)
        {
            return gap != ValueGap.UnknownStorage;
        }

        if(form != TypeForm.Unknown && form != TypeForm.UnknownValue)
        {
            return false;
        }

        if(gap == ValueGap.Creation)
        {
            return !facts.IsSpan(definition);
        }

        return gap != ValueGap.Refinement;
    }

    public static bool StorageNeedsValue(IMistType subject, IClosingFacts facts, ITypeReading reading)
    {
        var storage = facts.Unwrapped(subject);
        if(storage is ITupleType tuple)
        {
            for(var i = 0; i < tuple.ElementTypes.Count; i++)
            {
                if(StorageNeedsValue(tuple.ElementTypes[i], facts, reading))
                {
                    return true;
                }
            }

            return false;
        }

        return storage is IConstructedType closing && closing.Definition is IConcreteType definition && !definition.Modifiers.IsIntrinsic
            && Find(closing, ValueGap.Refinement, facts, reading) is not null;
    }

    public static ITypeParameter? NoValue(IMistType subject, LookupResult? member, IClosingFacts facts, ITypeReading reading)
    {
        if(member is { } found)
        {
            if(SlotRead(found, facts) is { } slot)
            {
                if(Leaves(facts.ClosingAt(subject, found).ArgumentOf(slot), ValueGap.Unspecified, subject, facts, reading))
                {
                    return slot;
                }

                return null;
            }

            if(!HoldsStorage(found, facts))
            {
                return null;
            }

            return SlotOf(Find(subject, ValueGap.Refinement, facts, reading)) ?? UnknownStorage(subject, found, facts, reading);
        }

        return SlotOf(Find(subject, ValueGap.Refinement, facts, reading));
    }

    private static ITypeParameter? SlotOf(UnfilledSlot? found)
    {
        if(found is { } unfilled)
        {
            return unfilled.Parameter;
        }

        return null;
    }

    private static ITypeParameter? UnknownStorage(IMistType subject, LookupResult member, IClosingFacts facts, ITypeReading reading)
    {
        var closing = facts.ClosingAt(subject, member);
        var current = DeclaringType(member) as IMemberType;
        while(current is IMemberType owner)
        {
            var parameters = owner.TypeParameters;
            for(var i = 0; i < parameters.Count; i++)
            {
                var parameter = parameters[i];
                if(RefinementDomains.HoldsOneValue(parameter, facts)
                    && Leaves(closing.ArgumentOf(parameter), ValueGap.UnknownStorage, owner, facts, reading))
                {
                    return parameter;
                }
            }

            current = owner.DeclaringType as IMemberType;
        }

        return null;
    }

    private static IMistType? DeclaringType(LookupResult member)
    {
        if(member is FieldResult stored)
        {
            return stored.DeclaringType;
        }

        if(member is PropertyResult property)
        {
            return property.DeclaringType;
        }

        return null;
    }

    private static ITypeParameter? SlotRead(LookupResult member, IClosingFacts facts)
    {
        if(member is PropertyResult property)
        {
            return facts.ProjectedSlot(property.Declared);
        }

        if(member is TypeResult named && named.Type is ITypeParameter slot && RefinementDomains.HoldsOneValue(slot, facts))
        {
            return slot;
        }

        return null;
    }

    public static bool HoldsStorage(LookupResult member, IClosingFacts facts)
    {
        if(member is FieldResult stored)
        {
            return stored.Declared.Modifiers.IsStatic;
        }

        return member is PropertyResult property && property.Declared.Modifiers.IsStatic && facts.HasBackingStorage(property.Declared);
    }

    public static ClosingRefusal? Refusal(IMistType subject, LookupResult? member, IClosingFacts facts, ITypeReading reading)
    {
        if(NoValue(subject, member, facts, reading) is { } parameter)
        {
            return new ClosingRefusal(parameter, MemberName(member, facts));
        }

        return null;
    }

    public static ClosingRefusal? CreationRefusal(IMistType subject, IClosingFacts facts, ITypeReading reading)
    {
        if(Find(subject, ValueGap.Creation, facts, reading) is { } unfilled)
        {
            return new ClosingRefusal(unfilled.Parameter, null);
        }

        return null;
    }

    private static string? MemberName(LookupResult? member, IClosingFacts facts)
    {
        if(member is FieldResult stored)
        {
            return stored.Declared.Name;
        }

        if(member is PropertyResult property && facts.ProjectedSlot(property.Declared) is null)
        {
            return property.Declared.Name;
        }

        return null;
    }
}