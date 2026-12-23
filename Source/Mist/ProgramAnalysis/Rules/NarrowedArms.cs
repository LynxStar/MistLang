using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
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
/// An earlier arm counts only where it tests the same constituent, and only for the part that can be read exactly.
/// An open type parameter is not judged: closing it with a union moves its tests into guards, which C# accepts.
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

        if(Target(later, input) is not var (target, constituent) || ReferenceEquals(target, input) || target is UnionType or UnknownType or ErrorType)
        {
            return false;
        }

        var within = new Within(target, interner);
        return MatchedValues.Covered(earlier.SelectMany(Alternatives).Select(pattern => within.Read(pattern, constituent)).OfType<Pattern>(), later, target);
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

    private sealed class Within(IMistType target, TypeInterner interner)
    {
        public Pattern? Read(Pattern pattern, IMistType? constituent)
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