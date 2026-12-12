using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class BooleanPatternConditions
{
    public static bool Requires(Pattern pattern)
    {
        return pattern switch
        {
            TypeTestPattern tested when UnknownUnions.Carrier(tested.NarrowedType) is not null => true,
            ComparisonPattern comparison => PromotesSingle(comparison),
            NegatedPattern negated => ContainsCondition(negated.Operand),
            DisjunctionPattern disjunction => disjunction.Operands.Any(ContainsCondition),
            _ => false,
        };
    }

    private static bool ContainsCondition(Pattern pattern)
    {
        return pattern switch
        {
            RegexPattern => true,
            TypeTestPattern tested when UnknownUnions.Carrier(tested.NarrowedType) is not null => true,
            ComparisonPattern comparison => PromotesSingle(comparison),
            NegatedPattern negated => ContainsCondition(negated.Operand),
            ConjunctionPattern conjunction =>
                (conjunction.UnionInput is { } input && UnknownUnions.Carrier(input) is not null && ContainsUnselectedVoid(conjunction))
                || conjunction.Operands.Any(ContainsCondition),
            DisjunctionPattern disjunction => disjunction.Operands.Any(ContainsCondition),
            TypeTestPattern { Refinement: { } refinement } => ContainsCondition(refinement),
            PropertyPattern property => property.Subpatterns.Any(subpattern => ContainsCondition(subpattern.Pattern))
                || (property.TypeTest?.Refinement is { } refinement && ContainsCondition(refinement)),
            TuplePattern tuple => tuple.Elements.Any(ContainsCondition),
            ListPattern list => list.Elements.Any(element => element.Subpattern is { } nested && ContainsCondition(nested)),
            _ => false,
        };
    }

    public static bool ContainsUnselectedVoid(Pattern pattern)
    {
        return pattern switch
        {
            NegatedPattern negated => ContainsUnselectedVoid(negated.Operand),
            ConjunctionPattern conjunction => conjunction.Operands.Any(ContainsUnselectedVoid),
            DisjunctionPattern disjunction => disjunction.Operands.Any(ContainsUnselectedVoid),
            _ => IsUnselectedVoid(pattern),
        };
    }

    public static bool IsUnselectedVoid(Pattern pattern)
    {
        return pattern is TypeTestPattern { Constituent: null, Binding: null, TestsAbsence: false } test
            && OptionalUnion.IsVoid(test.NarrowedType);
    }

    private static bool PromotesSingle(ComparisonPattern comparison)
    {
        return Unrefined(comparison.NarrowedType).FullyQualifiedName == WellKnownTypes.Single.FullyQualifiedName
            && Unrefined(comparison.Bound.Type).FullyQualifiedName == WellKnownTypes.Double.FullyQualifiedName;
    }

    private static IMistType Unrefined(IMistType type)
    {
        return TypeNameEmitter.Closed(type) switch
        {
            RefinedType refined => Unrefined(refined.BaseType),
            TypeAlias { AliasedType: { } aliased } => Unrefined(aliased),
            var closed => closed,
        };
    }

    // Boolean composition keeps a hoisted predicate inside its own not/or branch and preserves short circuiting.
    public static string Render(Pattern pattern, string value, Func<Pattern, string, string> structural, Func<Expression, string> expression, Func<TypeTestPattern, string> tested)
    {
        return pattern switch
        {
            TypeTestPattern carrierTest when UnknownUnions.Carrier(carrierTest.NarrowedType) is not null => UnknownUnions.Test(carrierTest, value, structural),
            RegexPattern regex => RegexLowering.IsFullMatch(value, RegexLowering.Quote(regex.Pattern)),
            ComparisonPattern comparison when PromotesSingle(comparison) => $"({value} {Symbol(comparison.Kind)} {expression(comparison.Bound)})",
            NegatedPattern negated => $"!({Render(negated.Operand, value, structural, expression, tested)})",
            ConjunctionPattern conjunction => $"({string.Join(" && ", conjunction.Operands.Select(operand => Render(operand, value, structural, expression, tested)))})",
            DisjunctionPattern disjunction => $"({string.Join(" || ", disjunction.Operands.Select(operand => Render(operand, value, structural, expression, tested)))})",
            TypeTestPattern { Refinement: { } refinement } typeTest => Refined(typeTest, refinement, value, structural, expression, tested),
            _ => structural(pattern, value),
        };
    }

    private static string Refined(TypeTestPattern typeTest, Pattern refinement, string value, Func<Pattern, string, string> structural, Func<Expression, string> expression, Func<TypeTestPattern, string> tested)
    {
        var narrowed = BodyEmitter.TemporaryName();
        var binding = typeTest.Binding is { } local ? $" && {narrowed} is var {LocalNames.Designation(local)}" : "";
        return $"({value} is {tested(typeTest)} {narrowed} && {Render(refinement, narrowed, structural, expression, tested)}{binding})";
    }

    private static string Symbol(ComparisonKind kind)
    {
        return kind switch
        {
            ComparisonKind.Equal => "==",
            ComparisonKind.LessThan => "<",
            ComparisonKind.LessThanOrEqual => "<=",
            ComparisonKind.GreaterThan => ">",
            ComparisonKind.GreaterThanOrEqual => ">=",
            _ => throw new InvalidOperationException(),
        };
    }
}