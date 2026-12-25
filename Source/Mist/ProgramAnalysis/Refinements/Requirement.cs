using System.Collections.Immutable;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Refinements;

/// <summary>
/// An Array's symbolic Length bound needs an instance to acquire numeric meaning. Null means no integral reading;
/// real, string and regex constant decisions belong to <see cref="LiteralPredicates"/>. For real families,
/// <see cref="RealRequirement.Literal"/> handles literal comparisons, leaving only symbolic bounds here.
/// </summary>
internal sealed record Requirement(Admitted Values, ImmutableArray<SymbolicBound> Bounds)
{
    public static readonly Requirement Anything = new(Admitted.Everything, []);

    public static Requirement? Of(Pattern? predicate, RealKind? real = null)
    {
        switch(predicate)
        {
            case ComparisonPattern flags when FlagPatterns.Contains(flags):
                return null;

            case null:
                return null;

            case ComparisonPattern comparison when Comparability.Misordered(comparison) is not null:
                return null;

            case ComparisonPattern { Kind: var kind, Bound: var bound } when real is { } family && RealRequirement.Compared(kind, bound, family) is not null:
                return Anything;

            case ComparisonPattern { Kind: var kind, Bound: var bound }:
                if(Constant(bound) is { } constant)
                {
                    return new Requirement(Interval(kind, constant), []);
                }

                return Symbol(bound, kind) is { } symbolic && (kind != ComparisonKind.Equal || symbolic.Operand is BinaryExpression or UnaryExpression)
                    ? new Requirement(Admitted.Everything, [symbolic])
                    : null;

            case ConjunctionPattern conjunction:
                {
                    var values = Admitted.Everything;
                    var bounds = ImmutableArray.CreateBuilder<SymbolicBound>();

                    foreach(var operand in conjunction.Operands)
                    {
                        if(Of(operand, real) is not { } part)
                        {
                            return null;
                        }

                        values = values.And(part.Values);
                        bounds.AddRange(part.Bounds);
                    }

                    return new Requirement(values, bounds.ToImmutable());
                }

            case DisjunctionPattern disjunction:
                {
                    var values = Admitted.Nothing;

                    foreach(var operand in disjunction.Operands)
                    {
                        if(Of(operand, real) is not { Bounds.Length: 0 } part)
                        {
                            return null;
                        }

                        values = values.Or(part.Values);
                    }

                    return new Requirement(values, []);
                }

            case NegatedPattern negated:
                return Of(negated.Operand, real) is { Bounds.Length: 0 } inner ? new Requirement(inner.Values.Not(), []) : null;

            case TypeTestPattern { Refinement: { } refinement }:
                return Of(refinement, real);

            case TypeTestPattern { NarrowedType: var narrowed } when OfType(narrowed, real) is { } named:
                return named;

            case CatchAllPattern:
                return Anything;

            default:
                return null;
        }
    }

    public static Requirement? OfType(IMistType type, RealKind? real = null)
    {
        switch(type)
        {
            case RefinedType refined:
                {
                    var own = Closed(Of(refined.Predicate, real), refined.Closing);
                    var beneath = OfType(refined.BaseType, real);
                    return own is null || (beneath is null && Refined(refined.BaseType) is not null) ? null : beneath is null ? own : own.And(beneath);
                }

            case TypeAlias { AliasedType: { } aliased }:
                return OfType(aliased, real);

            default:
                return null;
        }
    }

    // Admitted ends at long's last value, so a comparison against it reads the same as no bound for a type that goes further.
    public static bool ComparesWith(Pattern? predicate, long constant)
    {
        return predicate switch
        {
            ComparisonPattern comparison => Constant(comparison.Bound) == constant,
            ConjunctionPattern conjunction => conjunction.Operands.Any(operand => ComparesWith(operand, constant)),
            DisjunctionPattern disjunction => disjunction.Operands.Any(operand => ComparesWith(operand, constant)),
            NegatedPattern negated => ComparesWith(negated.Operand, constant),
            TypeTestPattern test => ComparesWith(test.Refinement, constant) || Names(test.NarrowedType, constant),
            _ => false,
        };
    }

    private static bool Names(IMistType type, long constant)
    {
        return type switch
        {
            RefinedType refined => refined.Closing.Count > 0 || ComparesWith(refined.Predicate, constant) || Names(refined.BaseType, constant),
            TypeAlias { AliasedType: { } aliased } => Names(aliased, constant),
            _ => false,
        };
    }

    public static Requirement? OfReal(IMistType type)
    {
        return RealRequirement.KindOf(type) is not { } kind ? null : OfType(type, kind) ?? (Refined(type) is null ? Anything : null);
    }

    public static Admitted? ValuesOf(IMistType type)
    {
        return type switch
        {
            LiftedType { Value: long value } => Admitted.Exactly(value),
            LiftedType { Value: int value } => Admitted.Exactly(value),
            LiftedType { Value: char value } => Admitted.Exactly(value),
            LiftedType { Value: bool value } => Admitted.Exactly(value ? 1 : 0),
            _ => OfType(type)?.Values,
        };
    }

    public static bool TrustsResultType(Expression? expression)
    {
        return expression switch
        {
            UnaryExpression { Operator.Modifiers.IsIntrinsic: false }
                or BinaryExpression { Operator.Modifiers.IsIntrinsic: false } => true,
            UnaryExpression or BinaryExpression => false,
            CloneExpression clone => TrustsResultType(clone.Source),
            _ => true,
        };
    }

    public static IMistType Unrefined(IMistType type)
    {
        return type switch
        {
            RefinedType refined => Unrefined(refined.BaseType),
            TypeAlias { AliasedType: { } aliased } => Unrefined(aliased),
            _ => type,
        };
    }

    public static bool IsIntegral(IMistType type)
    {
        return type.FullyQualifiedName is var name
            && (name == WellKnownTypes.Int32.FullyQualifiedName || name == WellKnownTypes.Int64.FullyQualifiedName
                || name == WellKnownTypes.Int16.FullyQualifiedName || name == WellKnownTypes.UInt32.FullyQualifiedName
                || name == WellKnownTypes.UInt64.FullyQualifiedName || name == WellKnownTypes.UInt16.FullyQualifiedName
                || name == WellKnownTypes.Byte.FullyQualifiedName || name == WellKnownTypes.SByte.FullyQualifiedName
                || name == WellKnownTypes.Char.FullyQualifiedName);
    }

    public static bool IsUnreadable(IMistType type)
    {
        return Refined(type) is not null && Stated(type) && OfType(type) is null;
    }

    private static bool Stated(IMistType type)
    {
        return Refined(type) is not RefinedType refined
            || (refined.Predicate is not null && !Comparability.IsRefused(refined) && Stated(refined.BaseType));
    }

    public static bool IsAnonymous(IMistType type)
    {
        return Refined(type) is RefinedType { IsAnonymous: true };
    }

    public static IMistType? Refined(IMistType type)
    {
        return type switch
        {
            RefinedType refined => refined,
            TypeAlias { AliasedType: { } aliased } => Refined(aliased),
            _ => null,
        };
    }

    public static long? Constant(Expression expression)
    {
        if(((expression is BinaryExpression binary && BitwiseOperators.IsBinary(binary.OperatorKind))
                || expression is UnaryExpression { OperatorKind: UnaryOperatorKind.BitwiseNot })
            && IntegralConstant.Fold(expression) is { } folded && folded >= long.MinValue && folded <= long.MaxValue)
        {
            return (long)folded;
        }

        return expression switch
        {
            LiteralExpression literal when IntegralConstant.Of(literal.Value) is { } value
                => value >= long.MinValue && value <= long.MaxValue ? (long)value : null,
            LiteralExpression { Value: char value } => value,
            LiteralExpression { Value: bool value } => value ? 1 : 0,
            MemberAccessExpression { Member: EnumMemberResult } access => EnumConstants.Of(access),
            UnaryExpression { OperatorKind: UnaryOperatorKind.Negate, Operator: null or { Modifiers.IsIntrinsic: true }, Operand: var operand }
                when Constant(operand) is { } constant && constant != long.MinValue => -constant,
            CloneExpression clone => Constant(clone.Source),
            _ when ClrConstant.Of(expression) is { } stored => Constant(stored),
            _ => null,
        };
    }

    public Requirement And(Requirement other)
    {
        return new Requirement(Values.And(other.Values), Bounds.AddRange(other.Bounds));
    }

    public static Admitted Interval(ComparisonKind kind, long constant)
    {
        return kind switch
        {
            ComparisonKind.Equal => Admitted.Exactly(constant),
            ComparisonKind.LessThan => Admitted.Below(constant),
            ComparisonKind.LessThanOrEqual => Admitted.AtMost(constant),
            ComparisonKind.GreaterThan => Admitted.Above(constant),
            _ => Admitted.AtLeast(constant),
        };
    }

    public static SymbolicBound? Symbol(Expression bound, ComparisonKind kind)
    {
        return bound switch
        {
            TypeReferenceExpression { ReferencedType: TypeParameter parameter } => new(parameter.Name, kind) { Named = parameter },
            MemberAccessExpression { Receiver: null or ThisExpression, MemberName: var name, Member: var found } => new(name, kind, MemberOf(found)),
            MemberAccessExpression { Receiver: LocalReferenceExpression { Local: var receiver }, MemberName: var name, Member: var found }
                when MemberOf(found) is { } member => new(name, kind, member) { Receiver = receiver },
            MemberAccessExpression { IsConditional: false, IsFailed: false, Receiver: LocalReferenceExpression { Local: var receiver }, Member: TypeResult { Type: TypeParameter { IsDependent: true } } } access
                => new(string.Empty, kind) { Named = (object?)receiver.Parameter ?? receiver, Operand = access },
            PropertyReferenceExpression { Property: var property } => new(property.Name, kind, property),
            FieldReferenceExpression { Field: var field } => new(field.Name, kind, field),
            LocalReferenceExpression local => new(local.Local.Name, kind) { Named = (object?)local.Local.Parameter ?? local.Local },
            BinaryExpression or UnaryExpression when Readable(bound, kind) => new(string.Empty, kind) { Operand = bound },
            _ => null,
        };
    }

    private static bool Readable(Expression operand, ComparisonKind kind)
    {
        return Constant(operand) is not null || operand switch
        {
            UnaryExpression { OperatorKind: UnaryOperatorKind.Negate, Operator: null or { Modifiers.IsIntrinsic: true }, Operand: var inner } => Readable(inner, kind),
            BinaryExpression { OperatorKind: BinaryOperatorKind.Add or BinaryOperatorKind.Subtract, Operator: null or { Modifiers.IsIntrinsic: true } } sum
                => Readable(sum.Left, kind) && Readable(sum.Right, kind),
            BinaryExpression { OperatorKind: BinaryOperatorKind.Multiply, Operator: null or { Modifiers.IsIntrinsic: true } } product
                => (Constant(product.Left) is not null && Readable(product.Right, kind)) || (Constant(product.Right) is not null && Readable(product.Left, kind)),
            BinaryExpression or UnaryExpression => false,
            _ => Symbol(operand, kind) is not null,
        };
    }

    private static object? MemberOf(LookupResult? found)
    {
        return found switch
        {
            PropertyResult { Property: var property } => property,
            FieldResult { Field: var field } => field,
            _ => null,
        };
    }

    private static Requirement? Closed(Requirement? own, IReadOnlyDictionary<TypeParameter, IMistType> closing)
    {
        if(own is null || closing.Count == 0)
        {
            return own;
        }

        var values = own.Values;
        var bounds = ImmutableArray.CreateBuilder<SymbolicBound>();

        foreach(var bound in own.Bounds)
        {
            if(bound.Named is TypeParameter parameter && closing.TryGetValue(parameter, out var argument))
            {
                if(ValuesOf(argument) is { } supplied && Lengths.Exact(supplied) is { } exact)
                {
                    values = values.And(Interval(bound.Kind, exact));
                    continue;
                }

                if(argument is TypeParameter { IsDependent: true } forwarded)
                {
                    bounds.Add(bound with { Named = forwarded });
                    continue;
                }

                if(argument is CapturedValue captured)
                {
                    bounds.Add(bound with { Named = captured.Capture });
                    continue;
                }
            }

            bounds.Add(bound);
        }

        return new Requirement(values, bounds.ToImmutable());
    }
}

/// <summary>
/// A bound a predicate names rather than states. <see cref="Member"/> is the property or field it names,
/// when it names one, so a use can read that member's type or lift (refinement-types R18) -- never the
/// flow, which does not cross a member -- and a bound with no member is met only by what the flow
/// relates to it, an array's or a span's `Length`. A bound with an <see cref="Operand"/> is an expression
/// over the predicate's names, `items.Length - start`, which only <see cref="Rules.ContractReader"/> reads,
/// as a term with each name bound; nothing that reads a bound by its name or member may treat it as one.
/// </summary>
internal sealed record SymbolicBound(string Name, ComparisonKind Kind, object? Member = null)
{
    public object? Named { get; init; }

    public LocalVariable? Receiver { get; init; }

    public Expression? Operand { get; init; }
}