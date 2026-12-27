using System.Collections.Immutable;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// The signature of everything a body can call, as far as <see cref="SignaturePass"/> has proved it. A
/// member with no entry proved nothing: a .NET member, or one of an ordinary type that reads no context and
/// keeps no readonly promise. A type that declares no constructor is a member here, under the type itself. A root
/// nothing can call has a signature too, under the root: a field's or a property's initializer, and the value of
/// a default-block entry or of an enum member. It says what that root reads from context.
/// </summary>
internal sealed class Signatures(
    IReadOnlyDictionary<object, MemberSignature> members, IReadOnlyDictionary<object, MemberSignature> getters, IReadOnlyDictionary<object, MemberSignature> setters,
    IReadOnlyDictionary<object, MemberSignature>? roots = null)
{
    private List<Asked>? asking;

    public static Signatures Empty => new(ImmutableDictionary<object, MemberSignature>.Empty, ImmutableDictionary<object, MemberSignature>.Empty, ImmutableDictionary<object, MemberSignature>.Empty);

    public MemberSignature Of(object member)
    {
        return Ask(members, member is Method { SourceDeclaration: { } declared } ? declared : member);
    }

    public MemberSignature OfGetter(object property)
    {
        return Ask(getters, Declared(property));
    }

    public MemberSignature OfSetter(object property)
    {
        return Ask(setters, Declared(property));
    }

    public MemberSignature OfRoot(object root)
    {
        return roots is null ? MemberSignature.Nothing : Ask(roots, root);
    }

    public (T Result, IReadOnlyList<Asked> Asked) Recording<T>(Func<T> check)
    {
        var asked = asking = [];

        try
        {
            return (check(), asked);
        }
        finally
        {
            asking = null;
        }
    }

    private MemberSignature Ask(IReadOnlyDictionary<object, MemberSignature> table, object key)
    {
        var answer = table.GetValueOrDefault(key, MemberSignature.Nothing);
        asking?.Add(new Asked(table, key, answer));

        return answer;
    }

    private static object Declared(object accessed)
    {
        return accessed is Property { DeclaringType: { } declaring } property && (property.Getter ?? property.Setter) is not null
            ? declaring.PropertiesList.Find(declared => ReferenceEquals(declared.Getter, property.Getter) && ReferenceEquals(declared.Setter, property.Setter)) ?? accessed
            : accessed;
    }
}

internal readonly record struct Asked(IReadOnlyDictionary<object, MemberSignature> Table, object Key, MemberSignature Answer)
{
    public bool Holds => Table.GetValueOrDefault(Key, MemberSignature.Nothing).ChecksAs(Answer);
}