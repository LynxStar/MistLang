using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// The signature of everything a body can call, built for the whole program before any body is checked. A
/// member with no entry proved nothing: a .NET member, or one of an ordinary type that reads no context and
/// keeps no readonly promise. A type that declares no constructor is a member here, under the type itself. A root
/// nothing can call has a signature too, under the root: a field's or a property's initializer, and the value of
/// a default-block entry or of an enum member. It says what that root reads from context.
/// </summary>
internal sealed class Signatures(
    IReadOnlyDictionary<object, MemberSignature> members, IReadOnlyDictionary<object, MemberSignature> getters, IReadOnlyDictionary<object, MemberSignature> setters,
    IReadOnlyDictionary<object, MemberSignature>? roots = null)
{
    public static Signatures Empty { get; } = new(new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>());

    public MemberSignature Of(object member)
    {
        return members.GetValueOrDefault(member is Method { SourceDeclaration: { } declared } ? declared : member, MemberSignature.Nothing);
    }

    public MemberSignature OfGetter(object property)
    {
        return getters.GetValueOrDefault(Declared(property), MemberSignature.Nothing);
    }

    public MemberSignature OfSetter(object property)
    {
        return setters.GetValueOrDefault(Declared(property), MemberSignature.Nothing);
    }

    public MemberSignature OfRoot(object root)
    {
        return roots?.GetValueOrDefault(root) ?? MemberSignature.Nothing;
    }

    private static object Declared(object accessed)
    {
        return accessed is Property { DeclaringType: { } declaring } property && (property.Getter ?? property.Setter) is not null
            ? declaring.PropertiesList.Find(declared => ReferenceEquals(declared.Getter, property.Getter) && ReferenceEquals(declared.Setter, property.Setter)) ?? accessed
            : accessed;
    }
}