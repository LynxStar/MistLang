using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

public interface IInferenceConversions
{
    bool IsIdentity(IMistType left, IMistType right);
    bool IsImplicit(IMistType source, IMistType target);
    IMistType Unrefined(IMistType candidate);
}

public sealed class TypeArgumentConflict
{
    public ITypeParameter Parameter { get; }
    public IReadOnlyList<IMistType> Bounds { get; }

    public TypeArgumentConflict(ITypeParameter parameter, IReadOnlyList<IMistType> bounds)
    {
        Parameter = parameter;
        Bounds = bounds;
    }
}

public readonly struct InferenceFreeze
{
    public bool Ready { get; }
    public TypeArgumentConflict? Conflict { get; }

    public InferenceFreeze(bool ready, TypeArgumentConflict? conflict)
    {
        Ready = ready;
        Conflict = conflict;
    }
}

public sealed class InferenceBounds
{
    private readonly List<List<IMistType>> slots;
    private readonly IInferenceConversions conversions;

    public InferenceBounds(int count, IInferenceConversions conversions)
    {
        slots = new List<List<IMistType>>(count);
        for(var i = 0; i < count; i++)
        {
            slots.Add(new List<IMistType>());
        }

        this.conversions = conversions;
    }

    public int Count => slots.Count;

    public InferenceBounds NewTrial()
    {
        return new InferenceBounds(Count, conversions);
    }

    public static int IndexOf(IReadOnlyList<ITypeParameter> parameters, ITypeParameter parameter)
    {
        for(var i = 0; i < parameters.Count; i++)
        {
            if(ReferenceEquals(parameters[i], parameter))
            {
                return i;
            }
        }

        return -1;
    }

    public bool CanRecord(int slot, bool firstOnly)
    {
        return slot >= 0 && (!firstOnly || slots[slot].Count == 0);
    }

    public void Record(int slot, IMistType actual, bool firstOnly)
    {
        if(CanRecord(slot, firstOnly))
        {
            Add(slots[slot], actual);
        }
    }

    public void LearnFrom(InferenceBounds learned, IList<IMistType?> fixedInputs)
    {
        for(var i = 0; i < Count; i++)
        {
            if(fixedInputs[i] is null)
            {
                foreach(var bound in learned.slots[i])
                {
                    Add(slots[i], bound);
                }
            }
        }
    }

    public bool CloseInto(IList<IMistType> closing)
    {
        for(var i = 0; i < Count; i++)
        {
            var slot = slots[i];
            if(slot.Count != 1)
            {
                return false;
            }

            closing[i] = slot[0];
        }

        return true;
    }

    public TypeArgumentConflict? FixInto(IReadOnlyList<ITypeParameter> parameters, IList<IMistType?> closing, TypeArgumentConflict? blocked)
    {
        var firstConflict = -1;
        var hasHole = false;
        for(var i = 0; i < Count; i++)
        {
            var slot = slots[i];
            if(slot.Count == 0)
            {
                hasHole = true;
            }
            else
            {
                var fixedType = Dominant(slot);
                closing[i] = fixedType;
                if(firstConflict < 0 && fixedType is null)
                {
                    firstConflict = i;
                }
            }
        }

        if(blocked is not null)
        {
            return blocked;
        }

        if(hasHole || firstConflict < 0)
        {
            return null;
        }

        return new TypeArgumentConflict(parameters[firstConflict], slots[firstConflict]);
    }

    public InferenceFreeze Freeze(IReadOnlyList<int> needed, IReadOnlyList<ITypeParameter> parameters, IList<IMistType?> fixedInputs)
    {
        for(var i = 0; i < needed.Count; i++)
        {
            if(slots[needed[i]].Count == 0)
            {
                return new InferenceFreeze(false, null);
            }
        }

        for(var i = 0; i < needed.Count; i++)
        {
            var index = needed[i];
            var slot = slots[index];
            if(Dominant(slot) is { } fixedType)
            {
                fixedInputs[index] = fixedType;
            }
            else
            {
                return new InferenceFreeze(false, new TypeArgumentConflict(parameters[index], slot));
            }
        }

        return new InferenceFreeze(true, null);
    }

    private void Add(List<IMistType> slot, IMistType actual)
    {
        foreach(var bound in slot)
        {
            if(ReferenceEquals(bound, actual) || conversions.IsIdentity(bound, actual))
            {
                return;
            }
        }

        slot.Add(actual);
    }

    private IMistType? Dominant(List<IMistType> bounds)
    {
        foreach(var candidate in bounds)
        {
            if(AllReach(bounds, candidate))
            {
                return candidate;
            }
        }

        foreach(var candidate in bounds)
        {
            if(AllReach(bounds, conversions.Unrefined(candidate)))
            {
                return candidate;
            }
        }

        return null;
    }

    private bool AllReach(List<IMistType> bounds, IMistType target)
    {
        foreach(var bound in bounds)
        {
            if(!conversions.IsImplicit(bound, target))
            {
                return false;
            }
        }

        return true;
    }
}