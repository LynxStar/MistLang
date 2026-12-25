using System.Runtime.CompilerServices;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed class NativeEnum
{
    private static ConditionalWeakTable<EnumType, NativeEnum> Representations { get; } = new();
    private readonly Dictionary<EnumMember, Int128?> numbers = [];

    private NativeEnum(EnumType type)
    {
        if(type.UnderlyingType is not { } underlying || BodyEmitter.Unaliased(underlying) is not StructType backing || !IntegralConstant.IsIntegral(backing))
        {
            return;
        }

        var distinct = new HashSet<Int128>();
        foreach(var member in type.MembersList)
        {
            if(member.Name == "value__" || member.Value is not { } value || DefaultConstant.Evaluate(value, numbers) is not Int128 number
                || !IntegralConstant.Fits(number, backing) || !distinct.Add(number))
            {
                return;
            }

            numbers[member] = number;
        }

        Supported = true;
    }

    private bool Supported { get; }

    public static bool Holds(EnumType type)
    {
        return Representations.GetValue(type, static key => new NativeEnum(key)).Supported;
    }

    public static Int128 Number(EnumType type, EnumMember member)
    {
        return Representations.GetValue(type, static key => new NativeEnum(key)).numbers[member]!.Value;
    }
}