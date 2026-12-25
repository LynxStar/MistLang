using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Whether an earlier switch arm answers a later one only because the specialization being emitted closed a type
/// either names: <c>string</c> before <c>T</c>, where T is string. The generic body is right as written, so nothing
/// is reported, while C# refuses the closed arm as unreachable. Nested patterns are compared part by part, and at
/// least one part has to be such a repeat. Two arms that name the same closed types in every instantiation are
/// Stage 5's to judge and are left alone.
/// </summary>
internal static class ClosedArmTests
{
    private enum Answer
    {
        None,
        Written,
        Closed,
    }

    public static bool Answers(Pattern earlier, Pattern later)
    {
        return Compared(earlier, later) is Answer.Closed;
    }

    /// <summary>
    /// The present type of the optional a closing collapses the tested union to, where the test asks for its absence.
    /// Such an optional is a C# nullable, so there is no carrier to hold <c>void</c>.
    /// </summary>
    public static IMistType? PresentBeside(TypeTestPattern test)
    {
        return test is { Constituent: not null, UnionInput: { } union, Binding: null } && OptionalUnion.IsVoid(test.NarrowedType)
            ? OptionalUnion.InnerType(BodyEmitter.Unaliased(TypeNameEmitter.Closed(union)))
            : null;
    }

    public static bool HoldsWholeOptional(TypeTestPattern test, IMistType subject)
    {
        return test is { Refinement: null, TestsAbsence: false, MovesScrutinee: false, Captures.Count: 0 }
            && BodyEmitter.Unaliased(test.NarrowedType) is TypeParameter && BodyEmitter.Unaliased(subject) is UnionType
            && BodyEmitter.Unaliased(TypeNameEmitter.Closed(test.NarrowedType)) is var tested
            && BodyEmitter.Unaliased(TypeNameEmitter.Closed(subject)) is var whole && OptionalUnion.IsOptional(tested) && UnknownUnions.Carrier(whole) is null
            && ConversionRelation.IsIdentity(tested, whole);
    }

    public static bool ExhaustClosedOptional(IEnumerable<Pattern> earlier)
    {
        var tests = earlier.SelectMany(pattern => pattern is DisjunctionPattern any ? any.Operands : [pattern]).OfType<TypeTestPattern>().ToList();
        return tests.Select(PresentBeside).OfType<IMistType>().FirstOrDefault() is { } present
            && tests.Exists(test => test.Refinement is null && Holds(TypeNameEmitter.Closed(test.NarrowedType), present));
    }

    private static Answer Compared(Pattern earlier, Pattern later)
    {
        return (earlier, later) switch
        {
            (DisjunctionPattern any, _) => Any(any.Operands.Select(operand => Compared(operand, later))),
            (_, DisjunctionPattern every) => All(every.Operands.Select(operand => Compared(earlier, operand))),
            (ConjunctionPattern every, _) => All(every.Operands.Select(operand => Compared(operand, later))),
            (_, ConjunctionPattern conjunction) => Any(conjunction.Operands.Select(operand => Compared(earlier, operand))),
            (CatchAllPattern, _) => Answer.Written,
            (PropertyPattern wide, PropertyPattern narrow) => All([Heading(wide.TypeTest, narrow.TypeTest), .. wide.Subpatterns.Select(member => Member(member, narrow))]),
            (_, PropertyPattern { TypeTest: { } heading }) => Compared(earlier, heading),
            (TypeTestPattern { Refinement: null, TestsAbsence: false } wide, TypeTestPattern { TestsAbsence: false } narrow) => Tested(wide, narrow),
            (TypeTestPattern { TestsAbsence: true }, TypeTestPattern { TestsAbsence: true }) => Answer.Written,
            (ComparisonPattern wide, ComparisonPattern narrow) => SameConstant(wide, narrow) ? Answer.Written : Answer.None,
            (TuplePattern wide, TuplePattern narrow) => Positions(wide, narrow),
            (ListPattern wide, ListPattern narrow) => Positions(wide, narrow),
            _ => Answer.None,
        };
    }

    private static Answer Tested(TypeTestPattern wide, TypeTestPattern narrow)
    {
        var asked = TypeNameEmitter.Closed(wide.NarrowedType);
        var held = TypeNameEmitter.Closed(narrow.NarrowedType);
        var written = ReferenceEquals(asked, wide.NarrowedType) && ReferenceEquals(held, narrow.NarrowedType);

        // An absent value answers no test of a parameter, so its present type is all the test still asks for.
        held = ConversionRelation.Unrefined(TypeNameEmitter.PresentOnly(narrow.NarrowedType) ?? held);
        asked = OptionalUnion.IsOptional(held) ? asked : Present(asked);
        return SameEntry(wide.Constituent, narrow.Constituent) && Holds(asked, held)
            ? written ? Answer.Written : Answer.Closed
            : Answer.None;
    }

    private static Answer Heading(TypeTestPattern? wide, TypeTestPattern? narrow)
    {
        return wide is null ? Answer.Written : narrow is null ? Answer.None : Compared(wide, narrow);
    }

    private static Answer Member(PropertySubpattern wide, PropertyPattern narrow)
    {
        return Any(narrow.Subpatterns
            .Where(member => Symbol(member) is { } symbol && ReferenceEquals(symbol, Symbol(wide)))
            .Select(member => Compared(wide.Pattern, member.Pattern)));
    }

    private static object? Symbol(PropertySubpattern member)
    {
        return member.Member switch
        {
            FieldResult field => field.Field,
            PropertyResult property => property.Property,
            ExtensionPropertyResult extension => extension.Property,
            _ => null,
        };
    }

    private static Answer Positions(TuplePattern wide, TuplePattern narrow)
    {
        return wide is { OpenPack: null, CorrelatedInput: null } && narrow.OpenPack is null && wide.Elements.Count == narrow.Elements.Count
            && SameEntry(wide.TestedType, narrow.TestedType) && SameEntry(wide.Constituent, narrow.Constituent)
                ? All(wide.Elements.Zip(narrow.Elements, Compared))
                : Answer.None;
    }

    private static Answer Positions(ListPattern wide, ListPattern narrow)
    {
        return wide.Elements.Select(element => element.IsSlice).SequenceEqual(narrow.Elements.Select(element => element.IsSlice))
            ? All(wide.Elements.Zip(narrow.Elements, (first, second) => first.Subpattern is not { } pattern ? Answer.Written
                : second.Subpattern is { } later ? Compared(pattern, later) : Answer.None))
            : Answer.None;
    }

    private static Answer Any(IEnumerable<Answer> answers)
    {
        return answers.DefaultIfEmpty(Answer.None).Max();
    }

    private static Answer All(IEnumerable<Answer> answers)
    {
        var every = answers.ToList();
        return every.Contains(Answer.None) ? Answer.None : every.DefaultIfEmpty(Answer.Written).Max();
    }

    private static bool Holds(IMistType asked, IMistType held)
    {
        return ConversionRelation.IsIdentity(held, asked) || ConversionRelation.Inherits(held, asked);
    }

    private static bool SameConstant(ComparisonPattern wide, ComparisonPattern narrow)
    {
        return wide.Kind == narrow.Kind && wide.Bound is LiteralExpression { Value: { } first } && narrow.Bound is LiteralExpression { Value: { } second }
            && first.Equals(second);
    }

    private static IMistType Present(IMistType type)
    {
        return OptionalUnion.InnerType(BodyEmitter.Unaliased(type)) ?? type;
    }

    private static bool SameEntry(IMistType? wide, IMistType? narrow)
    {
        return wide is null || narrow is null
            ? ReferenceEquals(wide, narrow)
            : ConversionRelation.IsIdentity(Present(TypeNameEmitter.Closed(wide)), Present(TypeNameEmitter.Closed(narrow)));
    }
}