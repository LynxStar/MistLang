using System.Runtime.CompilerServices;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Resolution;

public interface IDependentValuePool
{
    IMistType? FindLift(IMistType domain, object value, int hash);
    IMistType StoreLift(IMistType domain, object value, int hash);
    void ListLift(IMistType lift);
    IMistType? FindUnknown(IMistType domain);
    IMistType StoreUnknown(IMistType domain);
    IMistType? FindRefinement(IMistType domain, IMistType refinement, IMistType? contract, ITypeParameter? slot);
    IMistType StoreRefinement(IMistType domain, IMistType refinement, IMistType? contract, ITypeParameter? slot);
    bool IsDependent(ITypeParameter slot);
    bool IsPack(ITypeParameter slot);
    object? LiftedValue(IMistType argument);
    IMistType? Primitive(IMistType domain);
    bool Holds(IMistType primitive, object value);
}

public static class DependentValues
{
    public static IMistType LiftSigned(IDependentValuePool pool, IMistType domain, long value)
    {
        return Lift(pool, domain, value);
    }

    public static IMistType LiftUnsigned(IDependentValuePool pool, IMistType domain, ulong value)
    {
        if(value <= 9223372036854775807UL)
        {
            return LiftSigned(pool, domain, Convert.ToInt64(value));
        }

        return Lift(pool, domain, value);
    }

    public static IMistType LiftBoolean(IDependentValuePool pool, IMistType domain, bool value)
    {
        return Lift(pool, domain, value);
    }

    public static IMistType LiftCharacter(IDependentValuePool pool, IMistType domain, char value)
    {
        return Lift(pool, domain, value);
    }

    public static int Hash(IMistType domain, object value)
    {
        var hash = new HashCode();
        hash.Add(RuntimeHelpers.GetHashCode(domain));
        hash.Add(value);
        return hash.ToHashCode();
    }

    public static bool Same(IMistType domain, object value, IMistType otherDomain, object otherValue)
    {
        return ReferenceEquals(domain, otherDomain) && Equals(value, otherValue);
    }

    public static IMistType Lift(IDependentValuePool pool, IMistType domain, object value)
    {
        var hash = Hash(domain, value);
        if(pool.FindLift(domain, value, hash) is IMistType existing)
        {
            return existing;
        }

        var lift = pool.StoreLift(domain, value, hash);
        pool.ListLift(lift);
        return lift;
    }

    public static IMistType Read(IDependentValuePool pool, ITypeParameter slot, IMistType argument)
    {
        if(pool.IsDependent(slot) && !pool.IsPack(slot) && slot.Domain is IMistType domain)
        {
            var value = pool.LiftedValue(argument);
            if(value is not null && pool.Primitive(domain) is IMistType primitive && pool.Holds(primitive, value))
            {
                return Lift(pool, primitive, value);
            }
        }

        return argument;
    }

    public static IMistType Unknown(IDependentValuePool pool, IMistType domain)
    {
        return pool.FindUnknown(domain) ?? pool.StoreUnknown(domain);
    }

    public static IMistType Refinement(
        IDependentValuePool pool, IMistType domain, IMistType refinement, IMistType? contract, ITypeParameter? slot)
    {
        return pool.FindRefinement(domain, refinement, contract, slot)
            ?? pool.StoreRefinement(domain, refinement, contract, slot);
    }
}