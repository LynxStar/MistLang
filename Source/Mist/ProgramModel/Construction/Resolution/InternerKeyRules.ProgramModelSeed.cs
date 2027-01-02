using System.Runtime.CompilerServices;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Resolution;

public static class InternerKeyRules
{
    public static int ConstructedHash(
        IMistType definition, IReadOnlyList<IMistType> arguments, IMistType? enclosing, int? rank)
    {
        var hash = new HashCode();
        hash.Add(RuntimeHelpers.GetHashCode(definition));
        hash.Add(enclosing is null ? 0 : RuntimeHelpers.GetHashCode(enclosing));
        hash.Add(rank);
        for(var i = 0; i < arguments.Count; i++)
        {
            hash.Add(RuntimeHelpers.GetHashCode(arguments[i]));
        }

        return hash.ToHashCode();
    }

    public static bool SameConstructed(
        IMistType definition, IReadOnlyList<IMistType> arguments, IMistType? enclosing, int? rank,
        IMistType otherDefinition, IReadOnlyList<IMistType> otherArguments, IMistType? otherEnclosing, int? otherRank)
    {
        return ReferenceEquals(definition, otherDefinition) && ReferenceEquals(enclosing, otherEnclosing)
            && rank == otherRank && SameTypes(arguments, otherArguments);
    }

    public static int TypesHash(IReadOnlyList<IMistType> types)
    {
        var hash = new HashCode();
        for(var i = 0; i < types.Count; i++)
        {
            hash.Add(RuntimeHelpers.GetHashCode(types[i]));
        }

        return hash.ToHashCode();
    }

    public static bool SameTypes(IReadOnlyList<IMistType> types, IReadOnlyList<IMistType> other)
    {
        if(types.Count != other.Count)
        {
            return false;
        }

        for(var i = 0; i < types.Count; i++)
        {
            if(!ReferenceEquals(types[i], other[i]))
            {
                return false;
            }
        }

        return true;
    }

    public static int AnonymousHash(IReadOnlyList<string> names, IReadOnlyList<IMistType> types)
    {
        var hash = new HashCode();
        hash.Add(TypesHash(types));
        for(var i = 0; i < names.Count; i++)
        {
            hash.Add(names[i], StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }

    public static bool SameAnonymous(
        IReadOnlyList<string> names, IReadOnlyList<IMistType> types,
        IReadOnlyList<string> otherNames, IReadOnlyList<IMistType> otherTypes)
    {
        if(!SameTypes(types, otherTypes) || names.Count != otherNames.Count)
        {
            return false;
        }

        for(var i = 0; i < names.Count; i++)
        {
            if(!StringComparer.Ordinal.Equals(names[i], otherNames[i]))
            {
                return false;
            }
        }

        return true;
    }
}