using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.ProgramAnalysis.Refinements;

/// <summary>
/// The constants of a conjunction read at the type a test before them names: after <c>long q</c> the constant <c>1</c>
/// is a long, though the pattern still records the open type the whole conjunction was written over.
/// </summary>
internal static class ConjunctionConstants
{
    public static IReadOnlyList<Pattern> Narrowed(IReadOnlyList<Pattern> operands, Func<IMistType, bool> narrows, Func<ComparisonPattern, bool> retypes)
    {
        return [.. operands.Select((operand, i) => operands.Take(i).Select(Tested).LastOrDefault(tested => tested is not null) is { } tested
            && narrows(tested) ? Against(operand, tested, retypes) : operand)];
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

    private static Pattern Against(Pattern pattern, IMistType named, Func<ComparisonPattern, bool> retypes)
    {
        return pattern switch
        {
            ComparisonPattern constant when retypes(constant) => new ComparisonPattern(constant.Node, named, constant.Kind, constant.Bound) { IsExactEquality = constant.IsExactEquality },
            NegatedPattern negated when Against(negated.Operand, named, retypes) is var operand && !ReferenceEquals(operand, negated.Operand)
                => new NegatedPattern(negated.Node, negated.NarrowedType, operand),
            ConjunctionPattern every when Against(every.Operands, named, retypes) is { } operands => new ConjunctionPattern(every.Node, every.NarrowedType, operands) { UnionInput = every.UnionInput },
            DisjunctionPattern any when Against(any.Operands, named, retypes) is { } operands => new DisjunctionPattern(any.Node, any.NarrowedType, operands),
            _ => pattern,
        };
    }

    private static List<Pattern>? Against(IReadOnlyList<Pattern> operands, IMistType named, Func<ComparisonPattern, bool> retypes)
    {
        var read = operands.Select(operand => Against(operand, named, retypes)).ToList();
        return read.SequenceEqual(operands, ReferenceEqualityComparer.Instance) ? null : read;
    }
}