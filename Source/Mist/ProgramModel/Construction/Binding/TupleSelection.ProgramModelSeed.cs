using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

public interface ITupleLeaf
{
    bool Free { get; }
    bool Reached { get; }
}

public interface ITupleFit
{
    IUnionCandidate Entry { get; }
    bool Complete { get; }
}

public interface ITupleRelations
{
    IMistType Normalized(IMistType entity);
    bool Reaches(IMistType origin, IMistType destination);
}

public sealed class TupleSelection
{
    private readonly ITupleRelations relations;

    public TupleSelection(ITupleRelations relations)
    {
        this.relations = relations;
    }

    public static IReadOnlyList<ITupleLeaf>? Required(IUnionCandidate entry, Func<ITupleLeaf, bool> satisfies)
    {
        foreach(var slot in entry.Slots)
        {
            if(!slot.Free && !slot.Reached)
            {
                return null;
            }
        }

        var required = new List<ITupleLeaf>();
        foreach(var slot in entry.Slots)
        {
            if(!slot.Free && !satisfies(slot))
            {
                required.Add(slot);
            }
        }

        return required;
    }

    public bool IsTuple(IMistType entity)
    {
        return relations.Normalized(entity) is ITupleType;
    }

    public IMistType? Settled(IReadOnlyList<ITupleFit> fits, bool literal)
    {
        var count = 0;
        var complete = 0;
        IMistType? only = null;
        IMistType? held = null;
        foreach(var fit in fits)
        {
            if(IsTuple(fit.Entry.Constituent))
            {
                count++;
                only = fit.Entry.Constituent;
                if(fit.Complete)
                {
                    complete++;
                    held = fit.Entry.Constituent;
                }
            }
        }

        if(count == 1)
        {
            return only;
        }

        if(!literal && complete == 1)
        {
            return held;
        }

        return null;
    }

    public ITupleFit? Preferred(IReadOnlyList<ITupleFit> fits)
    {
        var members = new List<IMistType>();
        foreach(var fit in fits)
        {
            if(IsTuple(fit.Entry.Constituent))
            {
                members.Add(fit.Entry.Constituent);
            }
        }

        var selected = Selected(members);
        foreach(var fit in fits)
        {
            if(ReferenceEquals(fit.Entry.Constituent, selected))
            {
                return fit;
            }
        }

        return null;
    }

    public IReadOnlyList<IMistType> Rivals(IReadOnlyList<IUnionCandidate> entries, IReadOnlyList<ITupleFit> fits, bool byBase,
        Func<ITupleLeaf, bool> takes, Func<List<IMistType>, bool> resolves)
    {
        var taking = new List<IMistType>();
        var members = new List<IMistType>();
        foreach(var entry in entries)
        {
            if(IsTuple(entry.Constituent))
            {
                if(TakesAll(entry, takes))
                {
                    taking.Add(entry.Constituent);
                    members.Add(entry.Constituent);
                }
                else if(Fits(entry, fits))
                {
                    members.Add(entry.Constituent);
                }
            }
        }

        var rivals = taking;
        if(byBase)
        {
            rivals = members;
        }

        if(rivals.Count < 2 || MostSpecific(rivals) is not null || Selected(members) is not null || resolves(members))
        {
            return new List<IMistType>();
        }

        return rivals;
    }

    private static bool TakesAll(IUnionCandidate entry, Func<ITupleLeaf, bool> takes)
    {
        foreach(var slot in entry.Slots)
        {
            if(!takes(slot))
            {
                return false;
            }
        }

        return true;
    }

    private static bool Fits(IUnionCandidate entry, IReadOnlyList<ITupleFit> fits)
    {
        foreach(var fit in fits)
        {
            if(ReferenceEquals(fit.Entry, entry))
            {
                return true;
            }
        }

        return false;
    }

    private IMistType? Selected(List<IMistType> members)
    {
        var distinct = new List<IMistType>();
        foreach(var member in members)
        {
            var equivalent = false;
            foreach(var other in members)
            {
                if(!ReferenceEquals(member, other) && IsWithin(member, other) && IsWithin(other, member))
                {
                    equivalent = true;
                    break;
                }
            }

            if(!equivalent)
            {
                distinct.Add(member);
            }
        }

        return MostSpecific(distinct);
    }

    public IMistType? MostSpecific(IReadOnlyList<IMistType> members)
    {
        foreach(var member in members)
        {
            var narrowest = true;
            foreach(var other in members)
            {
                if(!IsWithin(member, other))
                {
                    narrowest = false;
                    break;
                }
            }

            if(narrowest)
            {
                return member;
            }
        }

        return null;
    }

    private bool IsWithin(IMistType origin, IMistType destination)
    {
        if(relations.Normalized(origin) is ITupleType source && relations.Normalized(destination) is ITupleType target)
        {
            if(source.ElementTypes.Count != target.ElementTypes.Count)
            {
                return false;
            }

            for(var i = 0; i < source.ElementTypes.Count; i++)
            {
                if(!IsWithin(source.ElementTypes[i], target.ElementTypes[i]))
                {
                    return false;
                }
            }

            return true;
        }

        return relations.Reaches(origin, destination);
    }
}