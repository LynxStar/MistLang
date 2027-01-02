using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal interface IArrayLiteralFacts
{
    IReadOnlyList<IFailureValue>? Elements(IFailureValue value);
    IConstructedType Array(IFailureValue literal);
    IMistType ElementType(IFailureValue literal);
    bool LacksType(IFailureValue literal);
    bool IsFailed(IFailureValue value);
    bool IsFailedType(IMistType entity);
    IMistType? Slot(IMistType target);
    IMistType Entry(IMistType slot, IFailureValue element);
    IMistType Close(IConstructedType array, IReadOnlyList<IMistType> arguments);
    bool Converts(IMistType source, IMistType target);
    bool Same(IMistType left, IMistType right);
    bool FitsElement(IFailureValue element, IMistType entry);
}

internal interface IArrayLiteralBuilder
{
    IFailureValue Retarget(IFailureValue literal, IMistType slot, IReadOnlyList<IFailureValue> elements, IMistType array);
    IFailureValue Convert(IFailureValue element, IMistType entry);
    void Report(IFailureValue literal, IReadOnlyList<IFailureValue> elements);
    IFailureValue Fail(IFailureValue literal, IReadOnlyList<IFailureValue> elements);
}

internal static class ArrayLiteralTargeting
{
    public static bool Fits(IFailureValue literal, IMistType target, IArrayLiteralFacts facts)
    {
        if(facts.Slot(target) is IMistType slot && !facts.IsFailedType(slot)
            && facts.Converts(Closing(literal, slot, facts), target)
            && facts.Elements(literal) is IReadOnlyList<IFailureValue> elements)
        {
            for(var i = 0; i < elements.Count; i++)
            {
                if(!FitsEntry(elements[i], facts.Entry(slot, elements[i]), facts))
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }

    private static bool FitsEntry(IFailureValue element, IMistType entry, IArrayLiteralFacts facts)
    {
        if(facts.Elements(element) is null)
        {
            return facts.FitsElement(element, entry);
        }

        return (!facts.LacksType(element) && facts.Converts(element.Type, entry)) || Fits(element, entry, facts);
    }

    public static bool IsNeeded(IFailureValue literal, IMistType target, IArrayLiteralFacts facts)
    {
        if(facts.LacksType(literal) || !facts.Converts(literal.Type, target))
        {
            return true;
        }

        if(facts.Slot(target) is IMistType slot && facts.Slot(slot) is not null && !facts.Same(facts.ElementType(literal), slot)
            && facts.Elements(literal) is IReadOnlyList<IFailureValue> elements)
        {
            for(var i = 0; i < elements.Count; i++)
            {
                if(facts.Elements(elements[i]) is null)
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }

    public static bool Takes(IFailureValue argument, IMistType parameter, bool retypes, IArrayLiteralFacts facts)
    {
        return facts.Elements(argument) is not null
            && (retypes || facts.LacksType(argument))
            && Fits(argument, parameter, facts);
    }

    public static bool TakesWhole(
        IFailureValue argument, IMistType collection, bool retypes, Func<bool> erasesLength, IArrayLiteralFacts facts)
    {
        return Takes(argument, collection, retypes, facts) || (retypes && erasesLength());
    }

    public static IFailureValue Settle(
        IFailureValue literal, IMistType? target, IArrayLiteralFacts facts, IArrayLiteralBuilder builder)
    {
        if(target is IMistType known)
        {
            if(!IsNeeded(literal, known, facts))
            {
                return literal;
            }

            if(Fits(literal, known, facts) && facts.Slot(known) is IMistType slot)
            {
                return At(literal, slot, facts, builder);
            }
        }

        return Typed(literal, facts, builder);
    }

    private static IFailureValue At(IFailureValue literal, IMistType slot, IArrayLiteralFacts facts, IArrayLiteralBuilder builder)
    {
        var entered = new List<IFailureValue>();
        if(facts.Elements(literal) is IReadOnlyList<IFailureValue> elements)
        {
            for(var i = 0; i < elements.Count; i++)
            {
                var element = elements[i];
                var entry = facts.Entry(slot, element);
                if(facts.Elements(element) is not null && facts.Slot(entry) is IMistType inner)
                {
                    entered.Add(At(element, inner, facts, builder));
                }
                else
                {
                    entered.Add(builder.Convert(element, entry));
                }
            }
        }

        return builder.Retarget(literal, slot, entered, Closing(literal, slot, facts));
    }

    public static IFailureValue Typed(IFailureValue value, IArrayLiteralFacts facts, IArrayLiteralBuilder builder)
    {
        if(facts.Elements(value) is IReadOnlyList<IFailureValue> elements && facts.LacksType(value))
        {
            var typed = new List<IFailureValue>();
            var failed = false;
            for(var i = 0; i < elements.Count; i++)
            {
                var element = Typed(elements[i], facts, builder);
                failed = failed || facts.IsFailed(element);
                typed.Add(element);
            }

            if(!failed)
            {
                builder.Report(value, typed);
            }

            return builder.Fail(value, typed);
        }

        return value;
    }

    private static IMistType Closing(IFailureValue literal, IMistType slot, IArrayLiteralFacts facts)
    {
        var array = facts.Array(literal);
        var arguments = new List<IMistType> { slot };
        for(var i = 1; i < array.TypeArguments.Count; i++)
        {
            arguments.Add(array.TypeArguments[i]);
        }

        return facts.Close(array, arguments);
    }
}