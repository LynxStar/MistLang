using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal interface ISlotUse
{
    bool IsStatic { get; }
    bool HasReceiver { get; }
    bool NamesType { get; }
    IMistType? BlockReceiver { get; }
    IReadOnlyList<ITypeParameter> BlockSlots { get; }
    IReadOnlyList<ITypeParameter> MethodSlots { get; }
    IReadOnlyList<IParameter> Inputs { get; }
    IMistType CloseBlock(IMistType subject);
    IMistType CloseMethod(IMistType subject);
}

internal static class SlotCarriers
{
    public static SlotRefusal? FirstUncarried(ISlotUse use, bool readsArguments, ISlotFacts facts)
    {
        return Receiver(use, facts) ?? Method(use, readsArguments, facts);
    }

    public static IMistType Shown(IMistType subject, ISlotFacts facts)
    {
        if(facts.IsUnknownValue(subject))
        {
            return facts.Top;
        }

        if(subject is IConstructedType constructed)
        {
            var arguments = ShownAll(constructed.TypeArguments, facts);
            IConstructedType? enclosing = null;
            if(constructed.Enclosing is IConstructedType outer && Shown(outer, facts) is IConstructedType shown)
            {
                enclosing = shown;
            }

            return facts.Construct(constructed.Definition, arguments, enclosing);
        }

        if(subject is IFunctionType function)
        {
            var inputs = ShownAll(function.ParameterTypes, facts);
            return facts.Function(inputs, Shown(function.ReturnType, facts), function.IsPure);
        }

        return subject;
    }

    private static IReadOnlyList<IMistType> ShownAll(IReadOnlyList<IMistType> types, ISlotFacts facts)
    {
        var shown = new List<IMistType>(types.Count);
        foreach(var subject in types)
        {
            shown.Add(Shown(subject, facts));
        }

        return shown;
    }

    private static SlotRefusal? Receiver(ISlotUse use, ISlotFacts facts)
    {
        if(use.BlockReceiver is IMistType receiver)
        {
            var readsReceiver = !use.IsStatic && use.HasReceiver && !use.NamesType;
            foreach(var slot in use.BlockSlots)
            {
                if(IsValueSlot(slot, facts) && IsUnknown(use.CloseBlock(slot), facts)
                    && (!readsReceiver || !CarriesDirectly(receiver, slot)))
                {
                    return new SlotRefusal(slot, Shown(use.CloseBlock(receiver), facts));
                }
            }
        }

        return null;
    }

    private static SlotRefusal? Method(ISlotUse use, bool readsArguments, ISlotFacts facts)
    {
        foreach(var slot in use.MethodSlots)
        {
            if(IsValueSlot(slot, facts) && IsUnknown(use.CloseMethod(slot), facts)
                && (!readsArguments || !AnyCarries(use.Inputs, slot))
                && Source(use.Inputs, slot, facts) is IMistType source)
            {
                return new SlotRefusal(slot, Shown(use.CloseMethod(source), facts));
            }
        }

        return null;
    }

    private static bool IsValueSlot(ITypeParameter slot, ISlotFacts facts)
    {
        return facts.IsDependent(slot) && !facts.IsPack(slot);
    }

    private static bool IsUnknown(IMistType argument, ISlotFacts facts)
    {
        return ReferenceEquals(argument, facts.Top) || facts.IsUnknownValue(argument);
    }

    private static IMistType? Source(IReadOnlyList<IParameter> inputs, ITypeParameter slot, ISlotFacts facts)
    {
        var parts = TypeWalkRole.Structure | TypeWalkRole.Qualification | TypeWalkRole.RefinedBase | TypeWalkRole.SpreadOperand;
        foreach(var input in inputs)
        {
            if(TypeGraphWalk.Any(input.Type, parts, facts.Walk, part => ReferenceEquals(part, slot)))
            {
                return input.Type;
            }
        }

        return null;
    }

    private static bool AnyCarries(IReadOnlyList<IParameter> inputs, ITypeParameter slot)
    {
        foreach(var input in inputs)
        {
            var carrier = input.Type;
            while(carrier is IConstructedType closing)
            {
                if(CarriesDirectly(closing, slot))
                {
                    return true;
                }

                carrier = closing.Enclosing;
            }
        }

        return false;
    }

    private static bool CarriesDirectly(IMistType subject, ITypeParameter slot)
    {
        if(subject is IConstructedType closing)
        {
            foreach(var argument in closing.TypeArguments)
            {
                if(ReferenceEquals(argument, slot))
                {
                    return true;
                }
            }
        }

        return false;
    }
}