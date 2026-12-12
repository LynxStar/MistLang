using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class BooleanPatternConditions
{
    public static bool Requires(Pattern pattern, IMistType? subject, IMistType? comparisonSubject)
    {
        return pattern switch
        {
            TypeTestPattern tested when UnknownUnions.Carrier(tested.NarrowedType) is not null => true,
            ComparisonPattern comparison => PromotesSingle(comparison),
            NegatedPattern negated => ContainsCondition(negated.Operand, subject, comparisonSubject),
            DisjunctionPattern disjunction => disjunction.Operands.Any(operand => ContainsCondition(operand, subject, comparisonSubject)),
            _ => false,
        };
    }

    public static bool ContainsCondition(Pattern pattern, IMistType? subject, IMistType? comparisonSubject)
    {
        return pattern switch
        {
            TypeTestPattern or PropertyPattern when AncestorPatterns.Tested(pattern, subject) is not null => true,
            RegexPattern => true,
            TypeTestPattern tested when UnknownUnions.Carrier(tested.NarrowedType) is not null => true,
            TypeTestPattern tested when BodyEmitter.Compared(tested.NarrowedType, comparisonSubject) => true,
            ComparisonPattern comparison => PromotesSingle(comparison),
            NegatedPattern negated => ContainsCondition(negated.Operand, subject, comparisonSubject),
            ConjunctionPattern conjunction => conjunction.Operands.Any(operand => ContainsCondition(operand, subject, comparisonSubject)),
            DisjunctionPattern disjunction => disjunction.Operands.Any(operand => ContainsCondition(operand, subject, comparisonSubject)),
            TypeTestPattern { Refinement: { } refinement } => ContainsCondition(refinement, subject, comparisonSubject),
            PropertyPattern property => property.Subpatterns.Any(subpattern => ContainsCondition(subpattern.Pattern, subpattern.MemberType, subpattern.MemberType))
                || (property.TypeTest?.Refinement is { } refinement && ContainsCondition(refinement, subject, comparisonSubject))
                || (property.TypeTest is { } compared && BodyEmitter.Compared(compared.NarrowedType, comparisonSubject)),
            TuplePattern tuple => tuple.Elements.Any(element => ContainsCondition(element, element.NarrowedType, null)),
            ListPattern list => list.Elements.Any(element => element.Subpattern is { } nested && ContainsCondition(nested, element.ScrutineeType, null)),
            _ => false,
        };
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
    public static string Render(Pattern pattern, string value, IMistType? subject, Func<Pattern, string, string> structural, Func<Expression, string> expression, Func<TypeTestPattern, string> tested)
    {
        return pattern switch
        {
            TypeTestPattern carrierTest when UnknownUnions.Carrier(carrierTest.NarrowedType) is not null => UnknownUnions.Test(carrierTest, value, structural),
            RegexPattern regex => RegexLowering.IsFullMatch(value, RegexLowering.Quote(regex.Pattern)),
            ComparisonPattern comparison when PromotesSingle(comparison) => $"({value} {Symbol(comparison.Kind)} {expression(comparison.Bound)})",
            NegatedPattern negated => $"!({Render(negated.Operand, value, subject, structural, expression, tested)})",
            ConjunctionPattern conjunction when conjunction.Operands.Any(BodyEmitter.TestsAncestor) || BodyEmitter.UnboxesForMemberReads(conjunction, subject)
                => match(conjunction, value),
            ConjunctionPattern conjunction => $"({string.Join(" && ", conjunction.Operands.Select(operand => Render(operand, value, subject, structural, expression, tested)))})",
            DisjunctionPattern disjunction => $"({string.Join(" || ", disjunction.Operands.Select(operand => Render(operand, value, subject, structural, expression, tested)))})",
            TypeTestPattern { Refinement: { } refinement } typeTest when !BodyEmitter.Compared(typeTest.NarrowedType)
                => Refined(typeTest, refinement, BodyEmitter.BooleanPatternReceiver(typeTest, value, subject), structural, expression, tested),
            PropertyPattern { TypeTest: null } property => match(property, PropertySubject(property, value, subject)),
            _ => match(pattern, value),
        };

        string match(Pattern nested, string receiver)
        {
            return structural(nested, BodyEmitter.BooleanPatternReceiver(nested, receiver, subject));
        }
    }

    private static string PropertySubject(PropertyPattern property, string value, IMistType? subject)
    {
        if(SlotBases.NarrowedSubject(property) is not { } narrowed || ReferenceEquals(narrowed, subject)
            || (SlotBases.Answered(narrowed) is null && SlotBases.Answered(subject) is null))
        {
            return value;
        }

        // Separate is expressions cannot carry C# pattern narrowing across the Boolean operator.
        return $"(({TypeNameEmitter.EmitAsPatternType(narrowed)})(object){value})";
    }

    private static string Refined(TypeTestPattern typeTest, Pattern refinement, string value, Func<Pattern, string, string> structural, Func<Expression, string> expression, Func<TypeTestPattern, string> tested)
    {
        var narrowed = BodyEmitter.TemporaryName();
        var binding = typeTest.Binding is { } local ? $" && {narrowed} is var {LocalNames.Of(local)}" : "";
        return $"({value} is {tested(typeTest)} {narrowed} && {Render(refinement, narrowed, typeTest.NarrowedType, structural, expression, tested)}{binding})";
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