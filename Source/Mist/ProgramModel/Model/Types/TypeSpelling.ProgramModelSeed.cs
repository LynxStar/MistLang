using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Model.Types;

internal static class TypeSpelling
{
    public static string Spell(
        IMistType type, ITypeReading reading, SpellingMode mode, string? writtenArguments, Func<IConstructedType, int, string?>? written)
    {
        return new TypeSpeller(reading, mode, written, null).Spell(Read(type, reading), writtenArguments);
    }

    public static IReadOnlyList<string> Distinguished(IReadOnlyList<IMistType> types, ITypeReading reading)
    {
        var parameters = new ShownParameters(reading);
        var plain = SpellAll(types, reading, parameters);
        if(parameters.Distinguish())
        {
            return SpellAll(types, reading, parameters);
        }

        return plain;
    }

    public static bool HoldsSlotRead(IMistType type, ITypeReading reading)
    {
        return reading.FormOf(type) == TypeForm.Value || HoldsValue(type, reading);
    }

    internal static string StripArity(string name)
    {
        return MistType.StripArity(name);
    }

    internal static bool IsSlot(IConstructedType constructed, int position, ITypeReading reading)
    {
        return ParameterAt(constructed.Definition, position, reading) is ITypeParameter parameter
            && reading.IsDependent(parameter) && reading.PackKindOf(parameter) == TypePackKind.None;
    }

    internal static ITypeParameter? ParameterAt(IMistType definition, int position, ITypeReading reading)
    {
        foreach(var parameter in reading.TypeParametersOf(definition))
        {
            if(parameter.Ordinal == position)
            {
                return parameter;
            }
        }

        return null;
    }

    private static IMistType Read(IMistType type, ITypeReading reading)
    {
        if(reading.FormOf(type) == TypeForm.Value)
        {
            return reading.DomainOf(type);
        }

        return type;
    }

    private static List<string> SpellAll(IReadOnlyList<IMistType> types, ITypeReading reading, ShownParameters parameters)
    {
        var spelled = new List<string>();
        foreach(var each in types)
        {
            spelled.Add(new TypeSpeller(reading, SpellingMode.Source, null, parameters).Spell(Read(each, reading), null));
        }

        return spelled;
    }

    private static bool HoldsValue(IMistType type, ITypeReading reading)
    {
        var form = reading.FormOf(type);
        if(form is TypeForm.Captured or TypeForm.UnknownValue or TypeForm.Refinement)
        {
            return true;
        }

        if(type is IConstructedType constructed)
        {
            for(var position = 0; position < constructed.TypeArguments.Count; position++)
            {
                if(!IsSlot(constructed, position, reading) && HoldsValue(constructed.TypeArguments[position], reading))
                {
                    return true;
                }
            }

            return constructed.Enclosing is IConstructedType enclosing && HoldsValue(enclosing, reading);
        }

        if(type is IUnionType union)
        {
            return AnyHoldsValue(union.Constituents, reading);
        }

        if(type is ITupleType tuple)
        {
            return AnyHoldsValue(tuple.ElementTypes, reading);
        }

        if(type is IFunctionType function)
        {
            return AnyHoldsValue(function.ParameterTypes, reading) || HoldsValue(function.ReturnType, reading);
        }

        return type is IRefinedType refined && reading.SpellsAsBase(refined) && HoldsValue(refined.BaseType, reading);
    }

    private static bool AnyHoldsValue(IReadOnlyList<IMistType> types, ITypeReading reading)
    {
        foreach(var each in types)
        {
            if(HoldsValue(each, reading))
            {
                return true;
            }
        }

        return false;
    }
}