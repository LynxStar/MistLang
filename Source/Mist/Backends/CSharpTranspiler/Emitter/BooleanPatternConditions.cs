using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class BooleanPatternConditions
{
    public static bool Requires(Pattern pattern, IMistType? subject = null, IMistType? comparisonSubject = null)
    {
        return pattern switch
        {
            TypeTestPattern or ConjunctionPattern when VoidPatterns.IsUnitPattern(pattern) => true,
            TypeTestPattern or PropertyPattern when UnknownUnions.Asked(pattern) is not null => true,
            ComparisonPattern comparison => EnumClosings.Declared(comparison.Bound.Type) is not null || ClosedPatterns.IsOfAnotherType(comparison) || PromotesSingle(comparison) || ReadsEnumValue(comparison),
            NegatedPattern negated => ContainsCondition(negated.Operand, subject, comparisonSubject),
            DisjunctionPattern disjunction => disjunction.Operands.Any(operand => ContainsCondition(operand, subject, comparisonSubject)),
            _ => false,
        };
    }

    public static bool ContainsCondition(Pattern pattern, IMistType? subject = null, IMistType? comparisonSubject = null)
    {
        return pattern switch
        {
            _ when HeldUnions.Tests(pattern, subject) => true,
            TypeTestPattern or PropertyPattern when AncestorPatterns.Tested(pattern, subject) is not null => true,
            RegexPattern => true,
            TypeTestPattern or PropertyPattern when VoidPatterns.IsUnitPattern(pattern) => true,
            ConjunctionPattern or PropertyPattern when BodyEmitter.ReadsThroughView(pattern, comparisonSubject) => true,
            TypeTestPattern or PropertyPattern when UnknownUnions.Asked(pattern) is not null || UnknownUnions.AsksAbsent(subject, HeldUnions.Asked(pattern)) => true,
            TypeTestPattern tested when BodyEmitter.Compared(tested.NarrowedType, comparisonSubject) => true,
            TypeTestPattern or TuplePattern when BodyEmitter.OpenedTuple((pattern as TuplePattern)?.TestedType ?? pattern.NarrowedType, comparisonSubject ?? subject) is not null => true,
            ComparisonPattern comparison => EnumClosings.Declared(comparison.Bound.Type) is not null || ClosedPatterns.IsOfAnotherType(comparison) || PromotesSingle(comparison) || ReadsEnumValue(comparison),
            NegatedPattern negated => ContainsCondition(negated.Operand, subject, comparisonSubject),
            ConjunctionPattern conjunction =>
                (conjunction.UnionInput is { } input && UnknownUnions.Carrier(input) is not null && ContainsUnselectedVoid(conjunction))
                || ClosedPatterns.Narrowed(conjunction).Operands.Any(operand => ContainsCondition(operand, subject, comparisonSubject)),
            DisjunctionPattern disjunction => disjunction.Operands.Any(operand => ContainsCondition(operand, subject, comparisonSubject)),
            TypeTestPattern { Refinement: { } refinement } => ContainsCondition(refinement, subject, comparisonSubject),
            PropertyPattern property => InstanceSlotReads.Of(property).Any()
                || BodyEmitter.ReadsClosingProperty(property)
                || property.Subpatterns.Any(subpattern => ContainsCondition(subpattern.Pattern, subpattern.MemberType, subpattern.MemberType))
                || (property.TypeTest?.Refinement is { } refinement && ContainsCondition(refinement, subject, comparisonSubject))
                || (property.TypeTest is { } compared && BodyEmitter.Compared(compared.NarrowedType, comparisonSubject))
                || UnknownClosings.ReadsMembers(property),
            TuplePattern tuple => ContainsCondition(tuple, BodyEmitter.MatchedElements(tuple, subject)),
            ListPattern list => BodyEmitter.ReadsClosingProperty(list) || list.Elements.Any(element => element.Subpattern is { } nested && ContainsCondition(nested, element.ScrutineeType, null)),
            _ => false,
        };
    }

    private static bool ContainsCondition(TuplePattern tuple, IReadOnlyList<IMistType>? slots)
    {
        return tuple.Elements.Where((element, ordinal) =>
            ContainsCondition(element, slots?[ordinal] is { } slot && (slot is TypeParameter || BodyEmitter.HoldsObject(slot)) ? slot : element.NarrowedType, null)).Any();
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

    public static string OfItsOwnType(ComparisonPattern comparison, string value, Func<Expression, string> expression)
    {
        if(FlagPatternEmitter.Test(comparison, value, expression) is { } flags)
        {
            return flags;
        }

        var bound = expression(comparison.Bound);
        if(EnumClosings.Declared(comparison.Bound.Type) is null)
        {
            return $"(object){value} is {(comparison.Kind == ComparisonKind.Equal ? "" : $"{Symbol(comparison.Kind)} ")}{bound}";
        }

        var held = BodyEmitter.TemporaryName();
        return $"(object){value} is {TypeNameEmitter.EmitAsPatternType(comparison.Bound.Type)} {held} && {held} == {bound}";
    }

    private static bool PromotesSingle(ComparisonPattern comparison)
    {
        return Unrefined(comparison.NarrowedType).FullyQualifiedName == WellKnownTypes.Single.FullyQualifiedName
            && Unrefined(comparison.Bound.Type).FullyQualifiedName == WellKnownTypes.Double.FullyQualifiedName;
    }

    /// <summary>
    /// A Mist enum is a struct that looks its value up, which no C# constant or relational pattern reaches, so a constant
    /// is compared with the value the enum converts to. A bare variant is the equality the callers write, and
    /// an underlying union is left to the refusal a constant over any union gets.
    /// </summary>
    private static bool ReadsEnumValue(ComparisonPattern comparison)
    {
        return MistEnum(comparison.NarrowedType) is not null
            && (comparison.Kind != ComparisonKind.Equal || EnumClosings.Declared(comparison.Bound.Type) is null)
            && (EnumValue(comparison.NarrowedType, "").Type is not UnionType union || OptionalUnion.IsOptional(union));
    }

    public static EnumType? MistEnum(IMistType type)
    {
        var unrefined = Unrefined(type);
        return EnumClosings.Declared(Unrefined(OptionalUnion.InnerType(unrefined) ?? unrefined)) is { Assembly.HasMistSource: true } declared ? declared : null;
    }

    private static (string Text, IMistType Type) EnumValue(IMistType type, string text)
    {
        while(MistEnum(type) is { UnderlyingType: { } underlying })
        {
            var optional = OptionalUnion.IsOptional(Unrefined(type));
            text = NativeEnum.Holds(MistEnum(type)!)
                ? $"(({TypeNameEmitter.Emit(underlying)}{(optional ? "?" : "")})({text}))"
                : text + (optional ? "?.Value" : ".Value");
            type = Unrefined(underlying);
        }

        return (text, type);
    }

    private static string ComparedValue(ComparisonPattern comparison, string value, string bound)
    {
        var (held, type) = EnumValue(comparison.NarrowedType, value);
        var (constant, family) = EnumValue(comparison.Bound.Type, bound);
        var number = ClrEnumNumber.Has(type) && !ClrEnumNumber.Has(family) ? $"({ClrEnumNumber.Compared(type)}?)" : "";

        return $"({number}{held} {Symbol(comparison.Kind)} {constant})";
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
            TypeTestPattern unitTest when VoidPatterns.IsUnitTest(unitTest) => "true",
            ConjunctionPattern or TypeTestPattern when HeldUnions.Tests(pattern, subject) => match(pattern, value),
            TypeTestPattern or PropertyPattern when UnknownUnions.Asked(pattern) is { } asked => UnknownUnions.Test(asked, value, subject, structural),
            RegexPattern regex => RegexLowering.IsFullMatch(value, RegexLowering.Quote(regex.Pattern)),
            ComparisonPattern comparison when FlagPatterns.Contains(comparison) => $"({FlagPatternEmitter.Test(comparison, value, expression)})",
            ComparisonPattern comparison when ClosedPatterns.IsOfAnotherType(comparison) => $"({OfItsOwnType(comparison, value, expression)})",
            ComparisonPattern comparison when PromotesSingle(comparison) => $"({value} {Symbol(comparison.Kind)} {expression(comparison.Bound)})",
            ComparisonPattern comparison when ReadsEnumValue(comparison) => ComparedValue(comparison, value, expression(comparison.Bound)),
            NegatedPattern negated => $"!({Render(negated.Operand, value, subject, structural, expression, tested)})",
            ConjunctionPattern conjunction when conjunction.Operands.Any(BodyEmitter.TestsAncestor) || BodyEmitter.UnboxesForMemberReads(conjunction, subject)
                || NarrowsForOperand(conjunction, subject) || BodyEmitter.NarrowsToUnion(conjunction)
                || BodyEmitter.ReadsThroughView(conjunction, subject: null)
                => match(conjunction, value),
            ConjunctionPattern conjunction => $"({string.Join(" && ", ClosedPatterns.Narrowed(conjunction).Operands.Select(operand => Render(operand, value, subject, structural, expression, tested)))})",
            DisjunctionPattern disjunction => $"({string.Join(" || ", disjunction.Operands.Select(operand => Render(operand, value, subject, structural, expression, tested)))})",
            TypeTestPattern { Refinement: { } refinement } typeTest when !BodyEmitter.Compared(typeTest.NarrowedType)
                => Refined(typeTest, refinement, BodyEmitter.BooleanPatternReceiver(typeTest, value, subject), structural, expression, tested),
            PropertyPattern { TypeTest: null } property => matchProperty(property),
            _ => match(pattern, value),
        };

        string match(Pattern nested, string receiver)
        {
            return structural(nested, BodyEmitter.BooleanPatternReceiver(nested, receiver, subject));
        }

        string matchProperty(PropertyPattern property)
        {
            var narrowed = SlotBases.NarrowedSubject(property);
            var nominal = SlotBases.Answered(narrowed);
            if(narrowed is null || ReferenceEquals(narrowed, subject)
                || (nominal is null && SlotBases.Answered(BodyEmitter.OptionalPatternSubject(subject) ?? subject) is null))
            {
                return match(property, value);
            }

            var testedType = TypeNameEmitter.EmitAsPatternType(narrowed);
            var receiver = $"(({testedType})(object){value})";
            if(nominal is null && TypeNameEmitter.IsValueKind(narrowed) && SlotBases.Answered(subject) is { Definition: StructType })
            {
                // C# matches a cast result by value. Retain getter updates to the shared working box even when the test fails.
                var working = BodyEmitter.TemporaryName();
                var condition = structural(property, working);
                var passed = BodyEmitter.TemporaryName();
                var storage = $"{TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.Unbox<{testedType}>((object){value})";
                return $"({receiver} is var {working} && {condition} is var {passed} && ({storage} = {working}) is var _ && {passed})";
            }

            return nominal is null ? structural(property, receiver) : match(property, receiver);
        }
    }

    private static bool NarrowsForOperand(ConjunctionPattern conjunction, IMistType? subject)
    {
        return !ContainsUnselectedVoid(conjunction) && (BodyEmitter.ReadsNarrowedType(conjunction, subject)
            || (BodyEmitter.ReadsSlot(conjunction) && (subject is null || !BodyEmitter.SameLocationType(subject, conjunction.NarrowedType))));
    }

    private static string Refined(TypeTestPattern typeTest, Pattern refinement, string value, Func<Pattern, string, string> structural, Func<Expression, string> expression, Func<TypeTestPattern, string> tested)
    {
        var narrowed = BodyEmitter.TemporaryName();
        var binding = typeTest.Binding is { } local ? $" && {narrowed} is var {LocalNames.Designation(local)}" : "";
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