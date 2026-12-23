using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The arms of a switch as the specialization being emitted closes their types, asked the containment question Stage 5
/// asked of the open ones. An arm covered only here is right in the generic body and refused by C# in this copy alone.
/// A pattern or an input the closing leaves as written is returned as the same object, which is how <see cref="Covered"/>
/// tells a switch no closing touches: that one is Stage 5's to judge. C# converts a constant to the closed type and so
/// refuses <c>1L</c> after <c>1</c> where T is long, while the generic body matches a constant only against a value of its
/// own type; an arm is left out only where both readings cover it.
/// </summary>
internal static class ClosedPatterns
{
    public static bool Covered(IReadOnlyList<Pattern> earlier, Pattern later, IMistType input)
    {
        if(earlier.Count == 0)
        {
            return false;
        }

        var closedInput = Closed(input);
        var closedLater = Closed(later);
        var closedEarlier = earlier.Select(pattern => Closed(pattern)).ToList();

        return (!ReferenceEquals(closedInput, input) || !ReferenceEquals(closedLater, later) || !closedEarlier.SequenceEqual(earlier, ReferenceEqualityComparer.Instance))
            && ((MatchedValues.Covered(closedEarlier, closedLater, closedInput) && CoveredAsTyped(earlier, later, closedInput))
                || ((AsksPresent(closedLater) || IsNeverNull(closedInput)) && closedEarlier.Exists(pattern => HoldsPresent(pattern, closedInput))));
    }

    private static bool CoveredAsTyped(IReadOnlyList<Pattern> earlier, Pattern later, IMistType input)
    {
        var typed = Closed(later, typed: true);
        return MatchedValues.IsEmpty(typed, input) || MatchedValues.Covered(earlier.Select(pattern => Closed(pattern, typed: true)), typed, input);
    }

    private static bool IsOfAnotherType(ComparisonPattern constant)
    {
        var held = Closed(constant.NarrowedType);
        return !ReferenceEquals(held, constant.NarrowedType)
            && !ConversionRelation.IsIdentity(Requirement.Unrefined(constant.Bound.Type), Requirement.Unrefined(OptionalUnion.InnerType(held) ?? held));
    }

    private static IReadOnlyList<Pattern> Narrowed(IReadOnlyList<Pattern> operands)
    {
        return [.. operands.Select((operand, i) => operands.Take(i).Select(Tested).LastOrDefault(tested => tested is not null) is { } tested
            && ReferenceEquals(Closed(tested), tested) ? Against(operand, tested) : operand)];
    }

    private static IMistType? Tested(Pattern pattern)
    {
        return pattern switch
        {
            TypeTestPattern { TestsAbsence: false } test => test.NarrowedType,
            PropertyPattern { TypeTest: { TestsAbsence: false } heading } => heading.NarrowedType,
            ConjunctionPattern every => every.Operands.Select(Tested).LastOrDefault(tested => tested is not null),
            _ => null,
        };
    }

    private static Pattern Against(Pattern pattern, IMistType named)
    {
        return pattern switch
        {
            ComparisonPattern constant => new ComparisonPattern(constant.Node, named, constant.Kind, constant.Bound),
            NegatedPattern negated => new NegatedPattern(negated.Node, negated.NarrowedType, Against(negated.Operand, named)),
            ConjunctionPattern every => new ConjunctionPattern(every.Node, every.NarrowedType, [.. every.Operands.Select(operand => Against(operand, named))]),
            DisjunctionPattern any => new DisjunctionPattern(any.Node, any.NarrowedType, [.. any.Operands.Select(operand => Against(operand, named))]),
            _ => pattern,
        };
    }

    private static bool HoldsPresent(Pattern pattern, IMistType input)
    {
        return pattern is PropertyPattern { TypeTest: null, Subpatterns.Count: 0, IsFailed: false }
            || (pattern is TypeTestPattern { Refinement: null, TestsAbsence: false, IsFailed: false, Constituent: null, NarrowedType: var tested }
            && (OptionalUnion.InnerType(input) ?? input) is var present
            && (ConversionRelation.IsIdentity(present, tested) || ConversionRelation.Inherits(present, tested)));
    }

    private static bool IsNeverNull(IMistType input)
    {
        return input is not EnumType { Assembly.HasMistSource: true } && TypeNameEmitter.IsValueKind(input);
    }

    private static bool AsksPresent(Pattern pattern)
    {
        return pattern is TypeTestPattern { TestsAbsence: false } or PropertyPattern or ComparisonPattern { Kind: ComparisonKind.Equal, Bound: LiteralExpression { Value: not null } };
    }

    private static IMistType Closed(IMistType type)
    {
        var closed = TypeNameEmitter.Closed(type);
        return ReferenceEquals(closed, type) ? type : Requirement.Unrefined(closed);
    }

    private static Pattern Closed(Pattern pattern, bool typed = false)
    {
        return pattern switch
        {
            TypeTestPattern test => Closed(test),
            PropertyPattern property => Closed(property, typed),
            NegatedPattern negated => Closed(negated.Operand, typed) is var operand && ReferenceEquals(operand, negated.Operand)
                ? negated : new NegatedPattern(negated.Node, Closed(negated.NarrowedType), operand),
            ConjunctionPattern every => Closed(typed ? Narrowed(every.Operands) : every.Operands, typed) is { } operands ? new ConjunctionPattern(every.Node, Closed(every.NarrowedType), operands) : every,
            DisjunctionPattern any => Closed(any.Operands, typed) is { } operands ? new DisjunctionPattern(any.Node, Closed(any.NarrowedType), operands) : any,
            TuplePattern { OpenPack: null } tuple => Closed(tuple, typed),
            ListPattern list => Closed(list, typed),
            ComparisonPattern constant when typed && IsOfAnotherType(constant)
                => new NegatedPattern(constant.Node, constant.NarrowedType, new CatchAllPattern(constant.Node, constant.NarrowedType, null)),
            _ => pattern,
        };
    }

    private static TypeTestPattern Closed(TypeTestPattern test)
    {
        var tested = Closed(TypeNameEmitter.PresentOnly(test.NarrowedType) ?? test.NarrowedType);
        var constituent = test.Constituent is { } entry ? Closed(TypeNameEmitter.PresentOnly(entry) ?? entry) : null;
        var testsAbsence = test.TestsAbsence || ClosedArmTests.PresentBeside(test) is not null;

        return ReferenceEquals(tested, test.NarrowedType) && ReferenceEquals(constituent, test.Constituent) && testsAbsence == test.TestsAbsence
            ? test
            : new TypeTestPattern(test.Node, tested, test.Binding, constituent, test.Refinement)
            {
                IsFailed = test.IsFailed,
                TestsAbsence = testsAbsence,
                TupleSlotConstituents = test.TupleSlotConstituents,
            };
    }

    private static PropertyPattern Closed(PropertyPattern property, bool typed)
    {
        var heading = property.TypeTest is { } test ? Closed(test) : null;
        var members = property.Subpatterns.Select(member => (Pattern: Closed(member.Pattern, typed), Type: Closed(member.MemberType))).ToList();
        var narrowed = Closed(property.NarrowedType);

        return ReferenceEquals(heading, property.TypeTest) && ReferenceEquals(narrowed, property.NarrowedType)
            && members.Zip(property.Subpatterns).All(pair => ReferenceEquals(pair.First.Pattern, pair.Second.Pattern) && ReferenceEquals(pair.First.Type, pair.Second.MemberType))
                ? property
                : new PropertyPattern(property.Node, narrowed,
                    [.. property.Subpatterns.Zip(members, (member, closed) => member with { Pattern = closed.Pattern, MemberType = closed.Type })], property.Binding, heading)
                {
                    IsFailed = property.IsFailed,
                };
    }

    private static TuplePattern Closed(TuplePattern tuple, bool typed)
    {
        var narrowed = Closed(tuple.NarrowedType);
        var elements = Closed(tuple.Elements, typed);

        return elements is null && ReferenceEquals(narrowed, tuple.NarrowedType)
            ? tuple
            : new TuplePattern(tuple.Node, elements ?? tuple.Elements, narrowed, tuple.TestedType, tuple.Binding)
            {
                IsFailed = tuple.IsFailed,
                CorrelatedInput = tuple.CorrelatedInput,
                Constituent = tuple.Constituent,
            };
    }

    private static ListPattern Closed(ListPattern list, bool typed)
    {
        var elements = list.Elements.Select(element => element with
        {
            Subpattern = element.Subpattern is { } part ? Closed(part, typed) : null,
            ScrutineeType = element.ScrutineeType is { } type ? Closed(type) : null,
        }).ToList();
        var narrowed = Closed(list.NarrowedType);

        return ReferenceEquals(narrowed, list.NarrowedType)
            && elements.Zip(list.Elements).All(pair => ReferenceEquals(pair.First.Subpattern, pair.Second.Subpattern) && ReferenceEquals(pair.First.ScrutineeType, pair.Second.ScrutineeType))
                ? list
                : new ListPattern(list.Node, elements, narrowed) { IsFailed = list.IsFailed, Reads = list.Reads, Slice = list.Slice };
    }

    private static IReadOnlyList<Pattern>? Closed(IReadOnlyList<Pattern> patterns, bool typed)
    {
        var closed = patterns.Select(pattern => Closed(pattern, typed)).ToList();
        return closed.SequenceEqual(patterns, ReferenceEqualityComparer.Instance) ? null : closed;
    }
}