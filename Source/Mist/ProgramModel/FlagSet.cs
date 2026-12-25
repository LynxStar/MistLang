using System.Numerics;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel;

/// <summary>
/// Reads each member's constant as the bits its own base stores. Widening a negative value with its sign
/// would turn on flags the base has no room for, and the top flag of a signed base would no longer be one flag.
/// </summary>
internal static class FlagSet
{
    public static IReadOnlyList<EnumMember> FlagMembers(EnumType type)
    {
        return [.. type.MembersList
            .Where(member => Bits(member) is { } bits && bits > 0 && (bits & (bits - 1)) == 0)
            .DistinctBy(Bits)
            .OrderBy(Bits)];
    }

    public static bool HasNoFlag(EnumMember member)
    {
        return Bits(member) == 0;
    }

    public static BigInteger? Bits(EnumMember member)
    {
        return member.FlagBits ?? ((member.Value as LiteralExpression)?.Value switch
        {
            sbyte value => unchecked((byte)value),
            byte value => value,
            short value => unchecked((ushort)value),
            ushort value => value,
            int value => unchecked((uint)value),
            uint value => value,
            long value => unchecked((ulong)value),
            ulong value => value,
            _ => null,
        });
    }
}