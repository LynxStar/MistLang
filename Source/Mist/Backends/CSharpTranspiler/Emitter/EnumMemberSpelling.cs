using System.Collections.Frozen;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A member is a static field of the record <see cref="EnumEmitter"/> writes, so it cannot take a name
/// the record already declares or inherits, the record's own name, or a name its generated bodies start a
/// qualified name with. Such a member is written under a name no Mist program can spell; its printed
/// name is unchanged. A CLR enum's members are named by the CLR.
/// </summary>
internal static class EnumMemberSpelling
{
    private static readonly FrozenSet<string> Taken = new[]
    {
        "Value", "get_Value", "set_Value", "Deconstruct", "EqualityContract", "get_EqualityContract", "PrintMembers", "Clone",
        "Equals", "GetHashCode", "GetType", "ToString", "ReferenceEquals", "MemberwiseClone", "Finalize",
        "op_Implicit", "op_Explicit", "op_Equality", "op_Inequality", DefaultSynthesis.FactoryName, "System",
    }.ToFrozenSet(StringComparer.Ordinal);

    public static string Of(EnumType type, string member)
    {
        return type.Assembly.HasMistSource && (Taken.Contains(member) || member == type.Name || member == Root(type))
            ? IdentifierSpelling.Generated(member, "")
            : IdentifierSpelling.Of(member);
    }

    public static string? Of(MemberAccessExpression access)
    {
        return access.Member is EnumMemberResult { DeclaringType: EnumType type } ? Of(type, access.MemberName) : null;
    }

    private static string Root(EnumType type)
    {
        return TypeNameEmitter.Emit(type).Split('.')[0].TrimStart('@');
    }
}