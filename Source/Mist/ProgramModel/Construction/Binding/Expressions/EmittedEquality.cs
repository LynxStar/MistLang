using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// Whether C# finds one <c>==</c> for a newtype's value and an enum's variant, which is how a variant pattern is
/// emitted. C# takes the operators the two types declare when one applies, and otherwise its own over the numbers,
/// <c>bool</c> and <c>string</c>, each side reaching a parameter by at most one declared conversion; several left
/// unbeaten are an ambiguity it refuses. The answer holds for the newtype and for its optional alike, so a declared
/// operator over two different value types does not count: C# lifts none of those.
/// </summary>
internal static class EmittedEquality
{
    private static readonly string[] BuiltIn =
    [
        WellKnownTypes.Int32.FullyQualifiedName, WellKnownTypes.UInt32.FullyQualifiedName,
        WellKnownTypes.Int64.FullyQualifiedName, WellKnownTypes.UInt64.FullyQualifiedName,
        "System.IntPtr", "System.UIntPtr",
        WellKnownTypes.Single.FullyQualifiedName, WellKnownTypes.Double.FullyQualifiedName, WellKnownTypes.Decimal.FullyQualifiedName,
        WellKnownTypes.Boolean.FullyQualifiedName, WellKnownTypes.String.FullyQualifiedName,
    ];

    public static bool Exists(IMistType newtype, EnumType constant, TypeInterner? interner)
    {
        var declared = OperatorSelection.DeclaredOn(newtype, OperatorKind.EqualEqual, arity: 2, interner)
            .Select(candidate => (Left: candidate.ParameterTypes[0], Right: candidate.ParameterTypes[1]))
            .Where(candidate => EmittedType.IsSame(candidate.Left, candidate.Right, interner)
                || !EmittedType.IsValue(candidate.Left) || !EmittedType.IsValue(candidate.Right))
            .Append((constant, constant))
            .Where(candidate => Converts(newtype, candidate.Left, interner) && Converts(constant, candidate.Right, interner))
            .ToList();

        if(declared.Count > 0)
        {
            return declared.Count(candidate => declared.TrueForAll(other =>
                StandardConversion.Exists(candidate.Left, other.Left, interner) && StandardConversion.Exists(candidate.Right, other.Right, interner))) == 1;
        }

        var builtIn = Array.FindAll(BuiltIn, target => ConvertsToBuiltIn(newtype, target, interner) && ConvertsToBuiltIn(constant, target, interner));

        return Array.Exists(builtIn, target => Array.TrueForAll(builtIn, other => IsNoWorse(target, other)));
    }

    private static bool IsNoWorse(string target, string other)
    {
        return target == other || StandardConversion.WidensNumerically(target, other) || (IsSigned(target) && IsUnsigned(other));
    }

    private static bool IsSigned(string name)
    {
        return name == WellKnownTypes.Int32.FullyQualifiedName || name == WellKnownTypes.Int64.FullyQualifiedName || name == "System.IntPtr";
    }

    private static bool IsUnsigned(string name)
    {
        return name == WellKnownTypes.UInt32.FullyQualifiedName || name == WellKnownTypes.UInt64.FullyQualifiedName || name == "System.UIntPtr";
    }

    private static bool Converts(IMistType from, IMistType to, TypeInterner? interner)
    {
        return StandardConversion.Exists(from, to, interner)
            || CallsOne(
                from, DeclaredOn(from).Concat(DeclaredOn(to)),
                result => EmittedType.IsSame(result, to, interner), result => StandardConversion.Exists(result, to, interner), interner);
    }

    private static bool ConvertsToBuiltIn(IMistType from, string to, TypeInterner? interner)
    {
        return CallsOne(from, DeclaredOn(from), result => name(result) == to, result => StandardConversion.WidensNumerically(name(result), to), interner);

        string name(IMistType result)
        {
            return EmittedType.Stored(result, interner).FullyQualifiedName;
        }
    }

    private static bool CallsOne(
        IMistType from, IEnumerable<(IMistType Parameter, IMistType Result)> functions,
        Func<IMistType, bool> isTarget, Func<IMistType, bool> widens, TypeInterner? interner)
    {
        var applicable = functions
            .Where(function => StandardConversion.Exists(from, function.Parameter, interner) && (isTarget(function.Result) || widens(function.Result)))
            .DistinctBy(function => (function.Parameter.FullyQualifiedName, function.Result.FullyQualifiedName))
            .ToList();
        var exact = applicable.Exists(function => isTarget(function.Result));

        return applicable.Count(function =>
            applicable.TrueForAll(other => StandardConversion.Exists(function.Parameter, other.Parameter, interner))
            && (exact ? isTarget(function.Result) : applicable.TrueForAll(other => StandardConversion.Exists(other.Result, function.Result, interner)))) == 1;
    }

    private static IEnumerable<(IMistType Parameter, IMistType Result)> DeclaredOn(IMistType type)
    {
        return type switch
        {
            EnumType { Assembly.HasMistSource: true, UnderlyingType: { } underlying } => [(type, underlying)],
            _ when EmittedType.IsPrimitive(type) => [],
            _ => ConversionRelation.DeclaredOn(type).Where(function => function.Operator.IsImplicit).Select(function => (function.Parameter, function.Result)),
        };
    }
}