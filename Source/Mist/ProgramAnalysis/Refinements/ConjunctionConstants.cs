using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.ProgramAnalysis.Refinements;

/// <summary>
/// The constants of a conjunction read at the type a test before them names: after <c>long q</c> the constant <c>1</c>
/// is a long, though the pattern still records the open type the whole conjunction was written over.
/// </summary>
internal static class ConjunctionConstants
{
    public static IReadOnlyList<Pattern> Narrowed(IReadOnlyList<Pattern> operands, Func<IMistType, bool> narrows)
    {
        return [.. operands.Select((operand, i) => operands.Take(i).Select(Tested).LastOrDefault(tested => tested is not null) is { } tested
            && narrows(tested) ? Against(operand, tested) : operand)];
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
}