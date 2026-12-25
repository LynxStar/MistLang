using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The number a variant is stored as: its position, counted from the default one round to the one before it, or from
/// the first where none is marked.
/// </summary>
internal static class EnumNumbers
{
    public static int Of(EnumType type, EnumMember member)
    {
        var count = type.MembersList.Count;
        return (type.MembersList.IndexOf(member) - Start(type) + count) % count;
    }

    public static EnumMember? Zero(EnumType type)
    {
        return type.MembersList.ElementAtOrDefault(Start(type));
    }

    public static string Storage(EnumType type)
    {
        return type.MembersList.Count switch
        {
            <= byte.MaxValue + 1 => "byte",
            <= ushort.MaxValue + 1 => "ushort",
            _ => "uint",
        };
    }

    private static int Start(EnumType type)
    {
        return Math.Max(0, type.MembersList.FindIndex(member => member.IsDefault));
    }
}