namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// The signature of everything a body can call, built for the whole program before any body is checked. A
/// member with no entry proved nothing: a .NET member, or one of an ordinary type that reads no context and
/// keeps no readonly promise.
/// </summary>
internal sealed class Signatures(IReadOnlyDictionary<object, MemberSignature> members, IReadOnlyDictionary<object, MemberSignature> getters, IReadOnlyDictionary<object, MemberSignature> setters)
{
    public static Signatures Empty { get; } = new(new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>());

    public MemberSignature Of(object member)
    {
        return members.GetValueOrDefault(member, MemberSignature.Nothing);
    }

    public MemberSignature OfGetter(object property)
    {
        return getters.GetValueOrDefault(property, MemberSignature.Nothing);
    }

    public MemberSignature OfSetter(object property)
    {
        return setters.GetValueOrDefault(property, MemberSignature.Nothing);
    }
}