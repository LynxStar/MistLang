using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal static class ConversionFacts
{
    public static bool IntegerLiteral(object? source, IMistType from, IMistType to)
    {
        return source is LiteralExpression or UnaryExpression { OperatorKind: UnaryOperatorKind.Negate, Operand: LiteralExpression }
            && TypeClasses.IsInteger(from) && TypeClasses.IsInteger(to)
            && ConstantConversion.IntegerConstant((Expression)source) is { } number && ConstantConversion.Fits(number, from, to);
    }

    public static List<(ConvertKind Kind, IMistType To)>? Route(CloneDerivation clones, IMistType from, IMistType to)
    {
        var route = ValueConversions.Route(from, to);
        if(route is null)
        {
            return null;
        }

        if(route[^1].Kind is ValueConversion.Enter or ValueConversion.Present or ValueConversion.Spread
            && (Unsupported(from, clones) || Unsupported(to, clones)))
        {
            return null;
        }

        if(TypeClasses.Unaliased(to) is UnknownType && Unsupported(from, clones))
        {
            return null;
        }

        return route.ConvertAll(step => (Kind(step.Kind), step.To));
    }

    private static bool Unsupported(IMistType type, CloneDerivation clones)
    {
        return TypeClasses.Of(type, clones, owned: true).Class == TypeClass.Unsupported;
    }

    public static IMistType? PresentSource(CloneDerivation clones, IMistType from, IMistType to)
    {
        return ValueConversions.PresentSource(from, to) is { } payload && !Unsupported(from, clones) && !Unsupported(to, clones)
            ? payload : null;
    }

    public static bool SameClosing(IMistType left, IMistType right)
    {
        return Defaultability.ClosingComparer.Equals(left, right);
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

    private static ConvertKind Kind(ValueConversion conversion)
    {
        return conversion switch
        {
            ValueConversion.UnitType => ConvertKind.UnitType,
            ValueConversion.EnumValue => ConvertKind.EnumValue,
            ValueConversion.EnumCopy => ConvertKind.EnumBits,
            ValueConversion.Retype => ConvertKind.Retype,
            ValueConversion.Widen => ConvertKind.Widen,
            ValueConversion.Upcast => ConvertKind.Upcast,
            ValueConversion.Present => ConvertKind.Present,
            ValueConversion.Enter => ConvertKind.Enter,
            ValueConversion.Spread => ConvertKind.Spread,
            _ => throw new ArgumentOutOfRangeException(nameof(conversion)),
        };
    }
}