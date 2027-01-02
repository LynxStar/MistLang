using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

public interface ICallTargeting
{
    int Count { get; }
    int ArgumentCount { get; }
    bool Explicit { get; }
    IReadOnlyList<IParameter> Parameters(int candidate);
    IReadOnlyList<ITypeParameter> TypeParameters(int candidate);
    IReadOnlyList<IMistType>? Stated(int candidate);
    void Path(int sole);
    void Associate();
    void AssociateCandidate(int sole);
    void Extend(int sole, IReadOnlyList<IMistType> stated);
    void Form(int sole);
}

public readonly struct CallPackTarget
{
    public int Index { get; }
    public ITypeParameter? Own { get; }
    public bool Inferring { get; }

    public CallPackTarget(int index, ITypeParameter? own, bool inferring)
    {
        Index = index;
        Own = own;
        Inferring = inferring;
    }
}

public readonly struct CallTargetPlan
{
    public int Sole { get; }
    public bool SettlesGroups { get; }
    public bool Defers { get; }
    public bool InfersParameters { get; }
    public CallPackTarget? Pack { get; }

    public CallTargetPlan(int sole, bool settlesGroups, bool defers, bool infersParameters, CallPackTarget? pack)
    {
        Sole = sole;
        SettlesGroups = settlesGroups;
        Defers = defers;
        InfersParameters = infersParameters;
        Pack = pack;
    }
}

public static class CallTargeting
{
    public static bool Fills(IReadOnlyList<IParameter> parameters, int count, IValueFacts facts, ICollectionFacts collections)
    {
        if(parameters.Count == count)
        {
            return true;
        }

        if(ValueSlots.FlattenedSlot(parameters, facts) is int flattened
            && ValueSlots.ElementOf(parameters[flattened], facts, collections) is null)
        {
            return false;
        }

        return ValueSlots.AcceptsCount(parameters, count, facts);
    }

    public static int Sole(ICallTargeting site, IValueFacts facts, ICollectionFacts collections)
    {
        var sole = -1;
        for(var i = 0; i < site.Count; i++)
        {
            if(Fills(site.Parameters(i), site.ArgumentCount, facts, collections))
            {
                var matches = true;
                if(site.Stated(i) is IReadOnlyList<IMistType> stated)
                {
                    matches = site.TypeParameters(i).Count == stated.Count;
                }

                if(matches)
                {
                    if(sole >= 0)
                    {
                        return -1;
                    }

                    sole = i;
                }
            }
        }

        return sole;
    }

    public static CallPackTarget? Absorbing(ICallTargeting site, int sole, IValueFacts facts)
    {
        var parameters = site.Parameters(sole);
        if(ValueSlots.FlattenedSlot(parameters, facts) is int slot
            && ValueSlots.PackParameterOf(parameters[slot], facts) is ITypeParameter pack)
        {
            ITypeParameter? own = null;
            foreach(var parameter in site.TypeParameters(sole))
            {
                if(ReferenceEquals(parameter, pack))
                {
                    own = pack;
                    break;
                }
            }

            return new CallPackTarget(slot, own, !site.Explicit);
        }

        return null;
    }

    public static CallTargetPlan Plan(ICallTargeting site, IValueFacts facts, ICollectionFacts collections)
    {
        var sole = Sole(site, facts, collections);
        site.Path(sole);
        if(sole < 0)
        {
            site.Associate();
        }
        else
        {
            site.AssociateCandidate(sole);
            if(site.Stated(sole) is IReadOnlyList<IMistType> stated)
            {
                site.Extend(sole, stated);
            }

            site.Form(sole);
        }

        var settles = sole < 0 || (!site.Explicit && site.TypeParameters(sole).Count > 0);
        CallPackTarget? pack = null;
        if(sole >= 0)
        {
            pack = Absorbing(site, sole, facts);
        }

        return new CallTargetPlan(sole, settles, settles && site.Count > 0, sole >= 0 && !site.Explicit, pack);
    }
}