using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Model;

internal static class SnapshotSpelling
{
    public static string Of(IMistType type, string? supplied, ITypeReading reading)
    {
        if(supplied is string chosen && !HoldsCapture(type, reading) && !TypeSpelling.HoldsSlotRead(type, reading))
        {
            return chosen;
        }

        return TypeSpelling.Spell(type, reading, SpellingMode.Source, null, null);
    }

    public static string Qualified(IMistType type, string? writtenArguments, ITypeReading reading)
    {
        return TypeSpelling.Spell(type, reading, SpellingMode.Qualified, writtenArguments, null);
    }

    private static bool HoldsCapture(IMistType type, ITypeReading reading)
    {
        if(type is IConstructedType constructed)
        {
            return AnyHoldsCapture(constructed.TypeArguments, reading)
                || (constructed.Enclosing is IConstructedType enclosing && HoldsCapture(enclosing, reading));
        }

        if(type is IUnionType union)
        {
            return AnyHoldsCapture(union.Constituents, reading);
        }

        if(type is ITupleType tuple)
        {
            return AnyHoldsCapture(tuple.ElementTypes, reading);
        }

        if(type is IFunctionType function)
        {
            return AnyHoldsCapture(function.ParameterTypes, reading) || HoldsCapture(function.ReturnType, reading);
        }

        return reading.FormOf(type) is TypeForm.Captured or TypeForm.Held;
    }

    private static bool AnyHoldsCapture(IReadOnlyList<IMistType> types, ITypeReading reading)
    {
        for(var position = 0; position < types.Count; position++)
        {
            if(HoldsCapture(types[position], reading))
            {
                return true;
            }
        }

        return false;
    }
}