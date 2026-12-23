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
/// tells a switch no closing touches: that one is Stage 5's to judge.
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
        var closedEarlier = earlier.Select(Closed).ToList();

        return (!ReferenceEquals(closedInput, input) || !ReferenceEquals(closedLater, later) || !closedEarlier.SequenceEqual(earlier, ReferenceEqualityComparer.Instance))
            && (MatchedValues.Covered(closedEarlier, closedLater, closedInput)
                || ((AsksPresent(closedLater) || IsNeverNull(closedInput)) && closedEarlier.Exists(pattern => HoldsPresent(pattern, closedInput))));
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

    private static Pattern Closed(Pattern pattern)
    {
        return pattern switch
        {
            TypeTestPattern test => Closed(test),
            PropertyPattern property => Closed(property),
            NegatedPattern negated => Closed(negated.Operand) is var operand && ReferenceEquals(operand, negated.Operand)
                ? negated : new NegatedPattern(negated.Node, Closed(negated.NarrowedType), operand),
            ConjunctionPattern every => Closed(every.Operands) is { } operands ? new ConjunctionPattern(every.Node, Closed(every.NarrowedType), operands) : every,
            DisjunctionPattern any => Closed(any.Operands) is { } operands ? new DisjunctionPattern(any.Node, Closed(any.NarrowedType), operands) : any,
            TuplePattern { OpenPack: null } tuple => Closed(tuple),
            ListPattern list => Closed(list),
            _ => pattern,
        };
    }

    private static TypeTestPattern Closed(TypeTestPattern test)
    {
        var tested = Closed(TypeNameEmitter.PresentOnly(test.NarrowedType) ?? test.NarrowedType);
        var constituent = test.Constituent is { } entry ? Closed(TypeNameEmitter.PresentOnly(entry) ?? entry) : null;

        return ReferenceEquals(tested, test.NarrowedType) && ReferenceEquals(constituent, test.Constituent)
            ? test
            : new TypeTestPattern(test.Node, tested, test.Binding, constituent, test.Refinement)
            {
                IsFailed = test.IsFailed,
                TestsAbsence = test.TestsAbsence,
                TupleSlotConstituents = test.TupleSlotConstituents,
            };
    }

    private static PropertyPattern Closed(PropertyPattern property)
    {
        var heading = property.TypeTest is { } test ? Closed(test) : null;
        var members = property.Subpatterns.Select(member => (Pattern: Closed(member.Pattern), Type: Closed(member.MemberType))).ToList();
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

    private static TuplePattern Closed(TuplePattern tuple)
    {
        var narrowed = Closed(tuple.NarrowedType);
        var elements = Closed(tuple.Elements);

        return elements is null && ReferenceEquals(narrowed, tuple.NarrowedType)
            ? tuple
            : new TuplePattern(tuple.Node, elements ?? tuple.Elements, narrowed, tuple.TestedType, tuple.Binding)
            {
                IsFailed = tuple.IsFailed,
                CorrelatedInput = tuple.CorrelatedInput,
                Constituent = tuple.Constituent,
            };
    }

    private static ListPattern Closed(ListPattern list)
    {
        var elements = list.Elements.Select(element => element with
        {
            Subpattern = element.Subpattern is { } part ? Closed(part) : null,
            ScrutineeType = element.ScrutineeType is { } type ? Closed(type) : null,
        }).ToList();
        var narrowed = Closed(list.NarrowedType);

        return ReferenceEquals(narrowed, list.NarrowedType)
            && elements.Zip(list.Elements).All(pair => ReferenceEquals(pair.First.Subpattern, pair.Second.Subpattern) && ReferenceEquals(pair.First.ScrutineeType, pair.Second.ScrutineeType))
                ? list
                : new ListPattern(list.Node, elements, narrowed) { IsFailed = list.IsFailed, Reads = list.Reads, Slice = list.Slice };
    }

    private static IReadOnlyList<Pattern>? Closed(IReadOnlyList<Pattern> patterns)
    {
        var closed = patterns.Select(Closed).ToList();
        return closed.SequenceEqual(patterns, ReferenceEqualityComparer.Instance) ? null : closed;
    }
}