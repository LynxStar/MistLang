using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Facts;

internal static class ConversionFacts
{
    public static bool DifferentDelegates(IMistType from, IMistType to)
    {
        return ValueConversions.DifferentDelegates(from, to);
    }

    public static List<(ValueConversion Kind, IMistType To)> Route(CloneDerivation clones, IMistType from, IMistType to,
        object? origin, bool explicitCast)
    {
        var route = ValueConversions.Route(from, to, origin, explicitCast)
            ?? throw new UnsupportedConstructException("conversion: analysis gives no route");
        foreach(var step in route)
        {
            if(TypeClasses.Of(step.To, clones, owned: true).Refusal is { } refusal)
            {
                throw new UnsupportedConstructException($"conversion: {step.Kind} with unsupported storage ({refusal})");
            }
        }

        return route;
    }

    public static IMistType? GuardedPayload(IMistType type)
    {
        return ValueConversions.GuardedPayload(type);
    }

    public static bool Forwards(MethodKey target, MethodKey slot)
    {
        var instance = target.Close();
        var contract = slot.Close();
        return instance.Parameters.SequenceEqual(contract.Parameters, Defaultability.ClosingComparer)
            && Preserves(instance.Result, contract.Result);
    }

    public static bool ImplementsView(IMistType concrete, IMistType view)
    {
        return ConversionRelation.WidensToUnknownArguments(concrete, view);
    }

    public static bool Preserves(IMistType from, IMistType to)
    {
        return ValueConversions.Preserves(from, to);
    }

    public static IEnumerable<ValueProbe> Probes(IMistType source, IMistType target)
    {
        return ValueConversions.Probes(source, target);
    }

    public static int? RequiredLength(IMistType type)
    {
        return ValueConversions.RequiredLength(type);
    }

    public static bool? KnownTest(IMistType source, IMistType target, bool varies)
    {
        return ValueConversions.KnownTest(source, target, varies);
    }

    public static ConvertKind Kind(ValueConversion conversion)
    {
        return conversion switch
        {
            ValueConversion.PackNumber => ConvertKind.PackNumber,
            ValueConversion.UnpackNumber => ConvertKind.UnpackNumber,
            ValueConversion.Number => ConvertKind.Number,
            ValueConversion.RegexText => ConvertKind.Text,
            ValueConversion.UnitType => ConvertKind.UnitType,
            ValueConversion.EnumValue => ConvertKind.EnumValue,
            ValueConversion.EnumCopy => ConvertKind.EnumBits,
            ValueConversion.Retype => ConvertKind.Retype,
            ValueConversion.Widen => ConvertKind.Widen,
            ValueConversion.Upcast => ConvertKind.Upcast,
            ValueConversion.Present => ConvertKind.Present,
            ValueConversion.Enter => ConvertKind.Enter,
            ValueConversion.Spread => ConvertKind.Spread,
            _ => throw new UnsupportedConstructException($"conversion: {conversion}"),
        };
    }
}