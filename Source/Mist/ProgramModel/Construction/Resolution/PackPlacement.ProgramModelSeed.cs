using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal interface IPackSlots
{
    bool IsUnbracketedPack(ITypeParameter parameter);
}

internal interface IPackValues
{
    IMistType? SpreadOperand(IMistType argument);
    IReadOnlyList<IMistType>? Elements(IMistType candidate);
    IMistType Adopt(IMistType pack);
    IMistType Lift(IReadOnlyList<IMistType> elements);
}

internal static class PackPlacement
{
    public static int? AbsorbingSlot(IReadOnlyList<ITypeParameter> parameters, IPackSlots slots)
    {
        for(var i = 0; i < parameters.Count; i++)
        {
            if(slots.IsUnbracketedPack(parameters[i]))
            {
                return i;
            }
        }

        return null;
    }

    public static bool AcceptsSpread(IReadOnlyList<ITypeParameter> parameters, int written, int position, IPackSlots slots)
    {
        if(AbsorbingSlot(parameters, slots) is { } absorbing)
        {
            return position >= absorbing && position < written - (parameters.Count - absorbing - 1);
        }

        return false;
    }

    public static int? SlotAt(IReadOnlyList<ITypeParameter> parameters, int written, int position, IPackSlots slots)
    {
        if(AbsorbingSlot(parameters, slots) is { } absorbing)
        {
            if(position < absorbing)
            {
                return position;
            }

            var fromEnd = parameters.Count - (written - position);
            if(fromEnd > absorbing)
            {
                return fromEnd;
            }

            return null;
        }

        if(position < parameters.Count)
        {
            return position;
        }

        return null;
    }

    public static IReadOnlyList<IMistType>? Bind(int slots, int absorbing, IReadOnlyList<IMistType> arguments, IPackValues values)
    {
        if(arguments.Count < slots - 1)
        {
            return null;
        }

        var bound = new List<IMistType>(slots);
        for(var i = 0; i < absorbing; i++)
        {
            bound.Add(arguments[i]);
        }

        var end = arguments.Count - (slots - absorbing - 1);
        var absorbed = new List<IMistType>(end - absorbing);
        for(var i = absorbing; i < end; i++)
        {
            Absorb(absorbed, arguments[i], values);
        }

        if(absorbed.Count == 1 && values.Elements(absorbed[0]) is not null)
        {
            bound.Add(values.Adopt(absorbed[0]));
        }
        else
        {
            bound.Add(values.Lift(absorbed));
        }

        for(var i = end; i < arguments.Count; i++)
        {
            bound.Add(arguments[i]);
        }

        return bound;
    }

    private static void Absorb(List<IMistType> absorbed, IMistType argument, IPackValues values)
    {
        if(values.SpreadOperand(argument) is { } operand && values.Elements(operand) is { } spliced)
        {
            absorbed.AddRange(spliced);
        }
        else
        {
            absorbed.Add(argument);
        }
    }
}