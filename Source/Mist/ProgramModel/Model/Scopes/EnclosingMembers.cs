using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Model.Scopes;

/// <summary>
/// A body bound away from the type it was written in reaches the static members of the types around that type
/// (newtypes spec Requirement 3.2), but neither its own type nor the C# type it is emitted in is nested there.
/// The result names the enclosing type that answered, closed as the source is, for the binder to write the name
/// through. A field stored on a plain type needs none, being emitted through the type that declares it.
/// </summary>
internal static class EnclosingMembers
{
    public static LookupResult Attribute(LookupResult found, LookupRequest request, MistType source, ConstructedType? enclosing, MistType? clone = null)
    {
        if(found is not (FieldResult or PropertyResult or MethodGroupResult))
        {
            return found;
        }

        foreach(var type in Outward(source.DeclaringType))
        {
            if(TypeMemberLookup.Find(type, request) is not NotFoundResult)
            {
                var closed = Closed(type, enclosing);

                return found is FieldResult { BaseConstructions.Count: 0 } && closed is not ConstructedType
                    ? found
                    : found with { Encloser = closed, IsWithinEncloser = IsOwn(closed) && Outward(clone?.DeclaringType).Contains(type) };
            }
        }

        return found;
    }

    private static IMistType? Closed(MistType type, ConstructedType? enclosing)
    {
        for(var closing = enclosing; closing is not null; closing = closing.Enclosing)
        {
            if(ReferenceEquals(closing.Definition, type))
            {
                return closing;
            }
        }

        return Outward(type).Any(open => open is IHasTypeParameters { TypeParametersList.Count: > 0 }) ? null : type;
    }

    private static bool IsOwn(IMistType? closed)
    {
        for(var closing = closed as ConstructedType; closing is not null; closing = closing.Enclosing)
        {
            if(closing.Definition is not IHasTypeParameters generic || !closing.TypeArguments.SequenceEqual(generic.TypeParametersList))
            {
                return false;
            }
        }

        return true;
    }

    private static IEnumerable<MistType> Outward(MistType? type)
    {
        for(var current = type; current is not null; current = current.DeclaringType)
        {
            yield return current;
        }
    }
}