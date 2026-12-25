using System.Runtime.CompilerServices;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed class NativeEnum
{
    private static ConditionalWeakTable<EnumType, NativeEnum> Representations { get; } = new();
    private readonly Dictionary<EnumMember, object?> numbers = [];
    private readonly string? obstacle;

    private NativeEnum(EnumType type)
    {
        obstacle = Obstacle(type);
    }

    public static bool Holds(EnumType type)
    {
        return Representations.GetValue(type, static key => new NativeEnum(key)).obstacle is null;
    }

    /// <summary>
    /// Constraints are also judged while bodies bind, when a member may have no value yet. Such an enum gets no reason
    /// and nothing is remembered: analysis judges the same constraint again once every value is bound.
    /// </summary>
    public static string? WhyNot(EnumType type)
    {
        var native = new NativeEnum(type);
        var isSettled = type.UnderlyingType is not (null or ErrorType) && native.numbers.Keys.All(member => member.Value?.Type is not (null or ErrorType));
        return isSettled ? native.obstacle : null;
    }

    public static Int128 Number(EnumType type, EnumMember member)
    {
        return (Int128)Representations.GetValue(type, static key => new NativeEnum(key)).numbers[member]!;
    }

    private string? Obstacle(EnumType type)
    {
        if(type.TypeParametersList.Count > 0)
        {
            return "C# enums cannot declare type parameters";
        }

        if(type.Packing is not null && type.FlagWidth > 64)
        {
            return "C# enums have at most 64 bits";
        }

        if(type.UnderlyingType is not { } underlying || BodyEmitter.Unaliased(underlying) is not StructType backing || !IntegralConstant.IsIntegral(backing))
        {
            return $"a C# enum cannot be backed by '{(type.UnderlyingType is { } refused ? TypeDisplay.Mist(refused) : "unknown")}'";
        }

        if(type.Packing?.Length is { } length && length * 8 != BitwiseOperators.Width(backing))
        {
            return "a C# enum cannot occupy the declared byte length";
        }

        var names = new Dictionary<Int128, string>();
        foreach(var member in type.MembersList)
        {
            if(member.Name == "value__")
            {
                return "C# reserves the enum member name 'value__'";
            }

            if(DefaultConstant.Read(type, member, numbers) is not Int128 number)
            {
                return $"the value of its member '{member.Name}' is not a C# constant";
            }

            if(!names.TryAdd(number, member.Name))
            {
                return $"its members '{names[number]}' and '{member.Name}' have the same number, which a C# enum cannot tell apart";
            }
        }

        return null;
    }
}