using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Judges an arm against the values of the type its own head tests, where the switch input is wider than that type
/// (a base class, <c>unknown</c>, a union constituent) and <see cref="MatchedSpaces"/> cannot state the arm over it.
/// A tuple arm is judged with each of its positions narrowed so.
/// An earlier arm counts only where it tests the same constituent, and only for the part that can be read exactly.
/// An open type parameter is not judged, and in a tuple only a catch-all counts for its position: closing it with a
/// union moves its tests into guards, which C# accepts.
/// </summary>
internal static class NarrowedArms
{
    public static bool Covered(IReadOnlyList<Pattern> earlier, Pattern later, IMistType input, TypeInterner interner)
    {
        if(input is TypeParameter || later.IsFailed)
        {
            return false;
        }

        if(later is DisjunctionPattern every)
        {
            return every.Operands.All(operand => Covered(earlier, operand, input, interner));
        }

        if(Narrowed(later, input, interner) is not { } within)
        {
            return false;
        }

        return MatchedValues.Covered(earlier.SelectMany(Alternatives).Select(within.Read).OfType<Pattern>(), later, within.Target);
    }

    private static Within? Narrowed(Pattern later, IMistType input, TypeInterner interner)
    {
        if(later is TuplePattern { TestedType: null, Constituent: null, OpenPack: null, CorrelatedInput: null } tuple)
        {
            return Elements(input) is { } types && types.Count == tuple.Elements.Count ? Narrowed(tuple, types, interner) : null;
        }

        return input is not TypeParameter && Target(later, input) is var (target, constituent) && !ReferenceEquals(target, input)
            && target is not (UnionType or UnknownType or ErrorType)
                ? new Within(target, constituent, interner)
                : null;
    }

    private static Within? Narrowed(TuplePattern tuple, IReadOnlyList<IMistType> types, TypeInterner interner)
    {
        var positions = tuple.Elements.Zip(types, (element, type) => (Within: Narrowed(element, type, interner), Type: type)).ToList();

        return positions.TrueForAll(position => position.Within is null)
            ? null
            : new Within(new TupleType([.. positions.Select(position => position.Within?.Target ?? position.Type)]), null, interner)
            {
                Positions = [.. positions.Select(position => position.Within ?? new Within(position.Type, null, interner) { IsWhole = true })],
            };
    }

    private static IReadOnlyList<IMistType>? Elements(IMistType input)
    {
        return Requirement.Unrefined(input) switch
        {
            INamedTupleType named => named.Underlying.ElementTypes,
            ITupleType tuple => tuple.ElementTypes,
            _ => null,
        };
    }

    private static (IMistType Type, IMistType? Constituent)? Target(Pattern later, IMistType input)
    {
        if(input is UnknownType && later is ComparisonPattern { Kind: ComparisonKind.Equal, Bound: LiteralExpression literal })
        {
            return (literal.Type, null);
        }

        return Head(later) is { Refinement: null, TestsAbsence: false, IsFailed: false, TupleSlotConstituents.Count: < 2 } head
            && Requirement.Refined(head.NarrowedType) is null
                ? (head.NarrowedType, head.Constituent)
                : null;
    }

    private static TypeTestPattern? Head(Pattern pattern)
    {
        return pattern switch
        {
            TypeTestPattern test => test,
            PropertyPattern property => property.TypeTest,
            ConjunctionPattern conjunction => Head(conjunction.Operands[0]),
            _ => null,
        };
    }

    private static IEnumerable<Pattern> Alternatives(Pattern pattern)
    {
        return pattern is DisjunctionPattern any ? any.Operands.SelectMany(Alternatives) : [pattern];
    }

    private sealed class Within(IMistType target, IMistType? tested, TypeInterner interner)
    {
        public IMistType Target => target;

        public IReadOnlyList<Within>? Positions { get; init; }

        public bool IsWhole { get; init; }

        public Pattern? Read(Pattern pattern)
        {
            return IsWhole ? target is TypeParameter && pattern is not CatchAllPattern ? null : pattern
                : Positions is { } positions ? Read(pattern, positions)
                : Read(pattern, tested);
        }

        private Pattern? ReadPosition(Pattern pattern)
        {
            return IsWhole || pattern is not DisjunctionPattern ? Read(pattern)
                : Alternatives(pattern).Select(Read).OfType<Pattern>().ToList() is { Count: > 0 } read ? new DisjunctionPattern(pattern.Node, target, read)
                : null;
        }

        private TuplePattern? Read(Pattern pattern, IReadOnlyList<Within> positions)
        {
            return pattern is TuplePattern { OpenPack: null, CorrelatedInput: null, IsFailed: false } tuple && tuple.Elements.Count == positions.Count
                && All(tuple.Elements.Zip(positions, (element, position) => position.ReadPosition(element))) is { } elements
                    ? new TuplePattern(tuple.Node, elements, target, null, null)
                    : null;
        }

        private Pattern? Read(Pattern pattern, IMistType? constituent)
        {
            return pattern switch
            {
                CatchAllPattern => pattern,
                TypeTestPattern test => Read(test, constituent),
                PropertyPattern { TypeTest: { } head } property => Read(head, constituent) is { } test
                    ? new PropertyPattern(property.Node, target, property.Subpatterns, null, test) { IsFailed = property.IsFailed }
                    : null,
                PropertyPattern => constituent is null ? pattern : null,
                ComparisonPattern comparison => IsTarget(comparison.NarrowedType is UnknownType ? comparison.Bound.Type : comparison.NarrowedType) ? pattern : null,
                NegatedPattern negated => Read(negated.Operand, constituent) is { } operand ? new NegatedPattern(negated.Node, target, operand) : null,
                ConjunctionPattern conjunction => Read(conjunction, constituent),
                DisjunctionPattern any => All(any.Operands.Select(operand => Read(operand, constituent))) is { } operands
                    ? new DisjunctionPattern(any.Node, target, operands)
                    : null,
                _ => null,
            };
        }

        private ConjunctionPattern? Read(ConjunctionPattern conjunction, IMistType? constituent)
        {
            var operands = new List<Pattern?>();

            foreach(var operand in conjunction.Operands)
            {
                operands.Add(Read(operand, constituent));
                constituent = Head(operand) is null ? constituent : null;
            }

            return All(operands) is { } read ? new ConjunctionPattern(conjunction.Node, target, read) : null;
        }

        private TypeTestPattern? Read(TypeTestPattern test, IMistType? constituent)
        {
            if(test.IsFailed || test.TestsAbsence || !MatchedSpaces.SameConstituent(test.Constituent, constituent))
            {
                return null;
            }

            return test.Refinement is null && Requirement.Refined(test.NarrowedType) is null
                && PatternAnalyzer.IsAlways(ConversionClassifier.Normalized(target, interner), ConversionClassifier.Normalized(test.NarrowedType, interner))
                    ? new TypeTestPattern(test.Node, target, null)
                    : test;
        }

        private bool IsTarget(IMistType type)
        {
            return ReferenceEquals(type, target) || ConversionRelation.IsIdentity(type, target);
        }

        private static IReadOnlyList<Pattern>? All(IEnumerable<Pattern?> patterns)
        {
            var read = patterns.ToList();
            return read.Contains(null) ? null : [.. read.OfType<Pattern>()];
        }
    }
}