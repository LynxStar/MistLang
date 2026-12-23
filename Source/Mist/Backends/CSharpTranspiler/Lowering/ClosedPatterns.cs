using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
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
/// tells a switch no closing touches: that one is Stage 5's to judge. C# converts a constant to the closed type, while the
/// generic body matches one only against a value of its own type, so a constant the closed value can never be
/// (<see cref="IsOfAnotherType"/>) is asked of the boxed value in a guard. C# reads such a guard as a test of every value and
/// refuses it after arms that match them all, which is what <see cref="Constants.Guarded"/> asks.
/// </summary>
internal static class ClosedPatterns
{
    private enum Constants
    {
        Converted,
        Typed,
        Guarded,
    }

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
                || MatchedValues.Covered(earlier.Select(pattern => Closed(pattern, Constants.Typed)), Closed(later, Constants.Guarded), closedInput)
                || ((AsksPresent(closedLater) || IsNeverNull(closedInput)) && closedEarlier.Exists(pattern => HoldsPresent(pattern, closedInput))));
    }

    private static bool CoveredAsTyped(IReadOnlyList<Pattern> earlier, Pattern later, IMistType input)
    {
        var typed = Closed(later, Constants.Typed);
        return MatchedValues.IsEmpty(typed, input) || MatchedValues.Covered(earlier.Select(pattern => Closed(pattern, Constants.Typed)), typed, input);
    }

    public static bool IsOfAnotherType(ComparisonPattern constant)
    {
        if((OptionalUnion.InnerType(constant.NarrowedType) ?? constant.NarrowedType) is not (TypeParameter or PackElementType))
        {
            return false;
        }

        var held = Closed(constant.NarrowedType);
        var present = Requirement.Unrefined(OptionalUnion.InnerType(held) ?? held);
        return present is not (TypeParameter or PackElementType or UnknownType or UnionType)
            && !ConversionRelation.IsIdentity(Requirement.Unrefined(constant.Bound.Type), present);
    }

    public static ConjunctionPattern Narrowed(ConjunctionPattern every)
    {
        var operands = Narrowed(every.Operands);
        return operands.SequenceEqual(every.Operands, ReferenceEqualityComparer.Instance)
            ? every
            : new ConjunctionPattern(every.Node, every.NarrowedType, operands) { IsFailed = every.IsFailed, UnionInput = every.UnionInput };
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
            ComparisonPattern constant when IsOfAnotherType(constant) => new ComparisonPattern(constant.Node, named, constant.Kind, constant.Bound),
            NegatedPattern negated when Against(negated.Operand, named) is var operand && !ReferenceEquals(operand, negated.Operand)
                => new NegatedPattern(negated.Node, negated.NarrowedType, operand),
            ConjunctionPattern every when Against(every.Operands, named) is { } operands => new ConjunctionPattern(every.Node, every.NarrowedType, operands) { UnionInput = every.UnionInput },
            DisjunctionPattern any when Against(any.Operands, named) is { } operands => new DisjunctionPattern(any.Node, any.NarrowedType, operands),
            _ => pattern,
        };
    }

    private static List<Pattern>? Against(IReadOnlyList<Pattern> operands, IMistType named)
    {
        var read = operands.Select(operand => Against(operand, named)).ToList();
        return read.SequenceEqual(operands, ReferenceEqualityComparer.Instance) ? null : read;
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
        return EnumClosings.Declared(input) is not { Assembly.HasMistSource: true } && TypeNameEmitter.IsValueKind(input);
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

    private static Pattern Closed(Pattern pattern, Constants constants = Constants.Converted)
    {
        return pattern switch
        {
            TypeTestPattern test => Closed(test),
            PropertyPattern property => Closed(property, constants),
            NegatedPattern negated when constants is Constants.Guarded && BodyWalker.DescendantsAndSelf(negated).OfType<ComparisonPattern>().Any(IsOfAnotherType)
                => new CatchAllPattern(negated.Node, negated.NarrowedType, null),
            NegatedPattern negated => Closed(negated.Operand, constants) is var operand && ReferenceEquals(operand, negated.Operand)
                ? negated : new NegatedPattern(negated.Node, Closed(negated.NarrowedType), operand),
            ConjunctionPattern every => Closed(constants is Constants.Converted ? every.Operands : Narrowed(every.Operands), constants) is { } operands ? new ConjunctionPattern(every.Node, Closed(every.NarrowedType), operands) : every,
            DisjunctionPattern any => Closed(any.Operands, constants) is { } operands ? new DisjunctionPattern(any.Node, Closed(any.NarrowedType), operands) : any,
            TuplePattern { OpenPack: null } tuple => Closed(tuple, constants),
            ListPattern list => Closed(list, constants),
            ComparisonPattern constant when constants is not Constants.Converted && IsOfAnotherType(constant)
                => new CatchAllPattern(constant.Node, constant.NarrowedType, null) is var every && constants is Constants.Guarded ? every : new NegatedPattern(constant.Node, constant.NarrowedType, every),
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

    private static PropertyPattern Closed(PropertyPattern property, Constants constants)
    {
        var heading = property.TypeTest is { } test ? Closed(test) : null;
        var members = property.Subpatterns.Select(member => (Pattern: Closed(member.Pattern, constants), Type: Closed(member.MemberType))).ToList();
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

    private static TuplePattern Closed(TuplePattern tuple, Constants constants)
    {
        var narrowed = Closed(tuple.NarrowedType);
        var elements = Closed(tuple.Elements, constants);

        return elements is null && ReferenceEquals(narrowed, tuple.NarrowedType)
            ? tuple
            : new TuplePattern(tuple.Node, elements ?? tuple.Elements, narrowed, tuple.TestedType, tuple.Binding)
            {
                IsFailed = tuple.IsFailed,
                CorrelatedInput = tuple.CorrelatedInput,
                Constituent = tuple.Constituent,
            };
    }

    private static ListPattern Closed(ListPattern list, Constants constants)
    {
        var elements = list.Elements.Select(element => element with
        {
            Subpattern = element.Subpattern is { } part ? Closed(part, constants) : null,
            ScrutineeType = element.ScrutineeType is { } type ? Closed(type) : null,
        }).ToList();
        var narrowed = Closed(list.NarrowedType);

        return ReferenceEquals(narrowed, list.NarrowedType)
            && elements.Zip(list.Elements).All(pair => ReferenceEquals(pair.First.Subpattern, pair.Second.Subpattern) && ReferenceEquals(pair.First.ScrutineeType, pair.Second.ScrutineeType))
                ? list
                : new ListPattern(list.Node, elements, narrowed) { IsFailed = list.IsFailed, Reads = list.Reads, Slice = list.Slice };
    }

    private static IReadOnlyList<Pattern>? Closed(IReadOnlyList<Pattern> patterns, Constants constants)
    {
        var closed = patterns.Select(pattern => Closed(pattern, constants)).ToList();
        return closed.SequenceEqual(patterns, ReferenceEqualityComparer.Instance) ? null : closed;
    }
}