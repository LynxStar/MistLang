using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;

/// <summary>
/// Whether C# finds one <c>==</c> for a newtype's value, plain or optional, and an enum's variant, which is how a
/// variant pattern is emitted. C# takes the operators the two types declare when one applies, and otherwise its own,
/// each side reaching a parameter by at most one declared conversion; several left unbeaten are an ambiguity it
/// refuses. An optional struct may find none where the struct itself finds one, because C# lifts a declared
/// <c>==</c> only when both its parameters are one value type.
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

    public static bool Exists(IMistType newtype, IMistType constant, TypeInterner? interner)
    {
        var (left, right) = (SlotOf(newtype, interner), SlotOf(constant, interner));

        var declared = OperatorSelection.DeclaredOn(left.Type, OperatorKind.EqualEqual, arity: 2, interner)
            .GroupBy(candidate => candidate.Owner.FullyQualifiedName)
            .Select(owned => owned
                .SelectMany(candidate => Forms(SlotOf(candidate.ParameterTypes[0], interner), SlotOf(candidate.ParameterTypes[1], interner), interner))
                .Where(applies).ToList())
            .FirstOrDefault(applicable => applicable.Count > 0) ?? [];

        var own = Forms(right, right, interner).Where(applies);

        if(EnumClosings.Declared(constant) is { Assembly.HasMistSource: true })
        {
            declared.AddRange(own);
        }
        else if(declared.Count == 0)
        {
            return own.Any();
        }

        if(declared.Count > 0)
        {
            return declared.Exists(candidate => declared.TrueForAll(other =>
                ReferenceEquals(candidate, other) || Beats(candidate, other, left, right, interner)));
        }

        var builtIn = BuiltIn.SelectMany(name => new[] { (Name: name, IsNullable: false), (Name: name, IsNullable: true) })
            .Where(target => ConvertsToBuiltIn(left, target, interner) && ConvertsToBuiltIn(right, target, interner))
            .ToList();

        return builtIn.Exists(target => builtIn.TrueForAll(other => IsNoWorse(target, other)));

        bool applies(Candidate candidate)
        {
            return Converts(left, candidate.Left, interner) && Converts(right, candidate.Right, interner);
        }
    }

    private static IEnumerable<Candidate> Forms(Slot left, Slot right, TypeInterner? interner)
    {
        yield return new Candidate(left, right, IsLifted: false);

        if(!left.IsNullable && EmittedType.IsValue(left.Type) && IsSame(left, right, interner))
        {
            yield return new Candidate(left with { IsNullable = true }, right with { IsNullable = true }, IsLifted: true);
        }
    }

    private static bool Beats(Candidate candidate, Candidate other, Slot left, Slot right, TypeInterner? interner)
    {
        var first = Compare(left, candidate.Left, other.Left, interner);
        var second = Compare(right, candidate.Right, other.Right, interner);

        return first >= 0 && second >= 0 && (first + second > 0
            || (!candidate.IsLifted && other.IsLifted && IsSame(candidate.Left, other.Left, interner) && IsSame(candidate.Right, other.Right, interner)));
    }

    private static int Compare(Slot from, Slot target, Slot other, TypeInterner? interner)
    {
        if(IsSame(target, other, interner))
        {
            return 0;
        }

        if(IsSame(from, target, interner) || IsSame(from, other, interner))
        {
            return IsSame(from, target, interner) ? 1 : -1;
        }

        var (narrower, wider) = (isBetter(target, other), isBetter(other, target));

        return narrower == wider ? 0 : narrower ? 1 : -1;

        bool isBetter(Slot better, Slot worse)
        {
            return Converts(better, worse, interner) || (IsSigned(better.Type.FullyQualifiedName) && IsUnsigned(worse.Type.FullyQualifiedName));
        }
    }

    private static bool IsNoWorse((string Name, bool IsNullable) target, (string Name, bool IsNullable) other)
    {
        return ((!target.IsNullable || other.IsNullable) && (target.Name == other.Name || StandardConversion.WidensNumerically(target.Name, other.Name)))
            || (IsSigned(target.Name) && IsUnsigned(other.Name));
    }

    private static bool IsSigned(string name)
    {
        return name == WellKnownTypes.Int32.FullyQualifiedName || name == WellKnownTypes.Int64.FullyQualifiedName || name == "System.IntPtr";
    }

    private static bool IsUnsigned(string name)
    {
        return name == WellKnownTypes.UInt32.FullyQualifiedName || name == WellKnownTypes.UInt64.FullyQualifiedName || name == "System.UIntPtr";
    }

    private static bool Converts(Slot from, Slot to, TypeInterner? interner)
    {
        return Standard(from, to, interner)
            || CallsOne(
                from, DeclaredOn(from.Type).Concat(DeclaredOn(to.Type)), to.IsNullable || !EmittedType.IsValue(to.Type),
                result => IsSame(result, to, interner), result => Standard(result, to, interner), interner);
    }

    private static bool ConvertsToBuiltIn(Slot from, (string Name, bool IsNullable) to, TypeInterner? interner)
    {
        return CallsOne(
            from, DeclaredOn(from.Type), to.IsNullable || to.Name == WellKnownTypes.String.FullyQualifiedName,
            result => result.Type.FullyQualifiedName == to.Name && result.IsNullable == to.IsNullable,
            result => (to.IsNullable || !result.IsNullable)
                && (result.Type.FullyQualifiedName == to.Name || StandardConversion.WidensNumerically(result.Type.FullyQualifiedName, to.Name)),
            interner);
    }

    private static bool CallsOne(
        Slot from, IEnumerable<(IMistType Parameter, IMistType Result)> functions, bool admitsNull,
        Func<Slot, bool> isTarget, Func<Slot, bool> widens, TypeInterner? interner)
    {
        var applicable = functions
            .Select(function => (Parameter: SlotOf(function.Parameter, interner), Result: SlotOf(function.Result, interner)))
            .Select(function => from.IsNullable && admitsNull && !function.Parameter.IsNullable && EmittedType.IsValue(function.Parameter.Type)
                ? (Parameter: function.Parameter with { IsNullable = true }, Result: function.Result with { IsNullable = EmittedType.IsValue(function.Result.Type) })
                : function)
            .Where(function => Standard(from, function.Parameter, interner) && widens(function.Result))
            .DistinctBy(function => (function.Parameter.Type.FullyQualifiedName, function.Parameter.IsNullable, function.Result.Type.FullyQualifiedName, function.Result.IsNullable))
            .ToList();
        var exact = applicable.Exists(function => isTarget(function.Result));

        return applicable.Count(function =>
            applicable.TrueForAll(other => Standard(function.Parameter, other.Parameter, interner))
            && (exact ? isTarget(function.Result) : applicable.TrueForAll(other => Standard(other.Result, function.Result, interner)))) == 1;
    }

    private static bool Standard(Slot from, Slot to, TypeInterner? interner)
    {
        return (to.IsNullable || !from.IsNullable || !EmittedType.IsValue(to.Type)) && StandardConversion.Exists(from.Type, to.Type, interner);
    }

    private static bool IsSame(Slot left, Slot right, TypeInterner? interner)
    {
        return left.IsNullable == right.IsNullable && EmittedType.IsSame(left.Type, right.Type, interner);
    }

    private static Slot SlotOf(IMistType type, TypeInterner? interner)
    {
        type = EmittedType.Stored(type, interner);

        return EmittedType.NullableValue(type) is { } value ? new Slot(EmittedType.Stored(value, interner), IsNullable: true) : new Slot(type, IsNullable: false);
    }

    private static IEnumerable<(IMistType Parameter, IMistType Result)> DeclaredOn(IMistType type)
    {
        return type switch
        {
            _ when EnumClosings.Declared(type) is { Assembly.HasMistSource: true } && EnumClosings.Underlying(type) is { } underlying => [(type, underlying)],
            _ when EmittedType.IsPrimitive(type) => [],
            _ => ConversionRelation.DeclaredOn(type).Where(function => function.Operator.IsImplicit).Select(function => (function.Parameter, function.Result)),
        };
    }

    private sealed record Candidate(Slot Left, Slot Right, bool IsLifted);

    private readonly record struct Slot(IMistType Type, bool IsNullable);
}