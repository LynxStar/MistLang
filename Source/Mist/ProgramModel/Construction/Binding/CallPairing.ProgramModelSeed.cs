using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

public interface ICallArguments
{
    bool Written { get; }
    bool Lambda(int index);
    bool TupleLiteral(int index);
    bool MethodGroup(int index);
    bool Contextual(int index);
    IMistType ArgumentType(int index);
    bool ConstantFits(int index, IMistType target);
    bool AlsoWhole(int index, IMistType target);
    bool LiftInbound { get; }
    IMistType Lift(int index, IParameter parameter, IMistType target);
    void Match(int original, IParameter declared, IParameter parameter, IMistType target);
}

public interface ILoneCandidate
{
    int Count { get; }
    IParameter ParameterAt(int index);
    bool ArrayLiteral(int index);
    bool NeedsConversion(int index, IMistType target);
    bool Fits(int index, IMistType target);
    void Retarget(int index, IMistType target);
    void MarkUnchecked();
}

public readonly struct CallShape
{
    public bool Expanded { get; }
    public int Collected { get; }
    public int Omitted { get; }
    public IMistType? Collection { get; }
    public bool HasValuePack { get; }

    public CallShape(bool expanded, int collected, int omitted, IMistType? collection, bool hasValuePack)
    {
        Expanded = expanded;
        Collected = collected;
        Omitted = omitted;
        Collection = collection;
        HasValuePack = hasValuePack;
    }
}

public static class CallPairing
{
    private static bool TakesElement(ICallArguments site, int index, IMistType collection, ICollectionFacts facts)
    {
        if(site.Written)
        {
            return site.Lambda(index) || site.TupleLiteral(index);
        }

        return (site.Lambda(index) || (!site.MethodGroup(index) && !site.Contextual(index)
            && !facts.Implicit(site.ArgumentType(index), collection) && !site.ConstantFits(index, collection)))
            && !site.AlsoWhole(index, collection);
    }

    public static CallShape Create(IReadOnlyList<IParameter> declared, IReadOnlyList<IParameter> parameters,
        int count, ICallArguments site, IValueFacts facts, ICollectionFacts collections)
    {
        var slot = ValueSlots.FlattenedSlot(parameters, facts) ?? -1;
        IMistType? element = null;
        IMistType? collection = null;
        var expanded = false;
        var collected = 0;
        if(slot >= 0 && ValueSlots.ElementOf(parameters[slot], facts, collections) is IMistType item)
        {
            element = item;
            var whole = parameters[slot].Type;
            collection = whole;
            expanded = count != parameters.Count || TakesElement(site, slot, whole, collections);
            collected = Math.Max(0, count - (parameters.Count - 1));
        }

        for(var i = 0; i < count; i++)
        {
            var position = ValueSlots.SlotOf(parameters, count, i, facts);
            if(position >= parameters.Count)
            {
                break;
            }

            var parameter = parameters[position];
            var original = ValueSlots.SlotOf(declared, count, i, facts);
            var target = parameter.Type;
            if(expanded && position == slot && element is IMistType selected)
            {
                target = selected;
            }

            if(site.LiftInbound)
            {
                target = site.Lift(i, parameter, target);
            }

            site.Match(original, declared[original], parameter, target);
        }

        return new CallShape(expanded, collected, ValueSlots.OmittedDefaults(parameters, count, facts), collection,
            collection is null && ValueSlots.FlattenedSlot(declared, facts) is not null);
    }

    public static bool? TakesCollectionWhole(CallShape shape, IParameter? parameter, IValueFacts facts)
    {
        if(shape.Collection is not null && parameter is IParameter supplied && facts.Flattened(supplied))
        {
            return !shape.Expanded;
        }

        return null;
    }

    public static IMistType? LoneCollection(CallShape shape)
    {
        if(shape.Expanded && shape.Collected == 1)
        {
            return shape.Collection;
        }

        return null;
    }

    public static void ForLoneCandidate(IMistType whole, ILoneCandidate site, IValueFacts facts)
    {
        for(var i = 0; i < site.Count; i++)
        {
            if(facts.Flattened(site.ParameterAt(i)) && site.ArrayLiteral(i)
                && (!site.NeedsConversion(i, whole) || site.Fits(i, whole)))
            {
                site.Retarget(i, whole);
                return;
            }
        }

        site.MarkUnchecked();
    }

    public static int Prefer(CallShape left, CallShape right, ICollectionFacts facts)
    {
        if(left.Expanded != right.Expanded)
        {
            if(left.Expanded)
            {
                return 1;
            }

            return -1;
        }

        if(left.Expanded)
        {
            if(left.Collected != right.Collected)
            {
                return left.Collected.CompareTo(right.Collected);
            }

            if(left.Collection is IMistType a && right.Collection is IMistType b)
            {
                var order = CollectionRules.Compare(a, b, facts);
                if(order != 0)
                {
                    return order;
                }
            }
        }

        var leftSuppliesAll = left.Omitted == 0;
        var rightSuppliesAll = right.Omitted == 0;
        if(leftSuppliesAll == rightSuppliesAll)
        {
            return 0;
        }

        if(leftSuppliesAll)
        {
            return -1;
        }

        return 1;
    }
}