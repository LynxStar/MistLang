using System.Collections.Immutable;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.ProgramAnalysis.Refinements;

internal static partial class MatchedSpaces
{
    // The constant and the shape are separate dimensions though one fixes the other: C# never relates them,
    // so it runs an arm for "" after one for { Length: 0 }, and Covered must allow everything C# can run.
    private static ValueAlgebra<object> Text(IMistType structure, bool nullable)
    {
        var constants = Constants();
        var shape = Sequence(structure, nullable: false);
        var boxes = new Boxes([constants, shape]);
        IReadOnlyList<object?[]> everything = [Boxes.Everything];

        var space = new ValueAlgebra<IReadOnlyList<object?[]>>(
            everything, [],
            boxes.Meet,
            (left, right) => Limited([.. left, .. right]),
            values => boxes.Subtract(everything, values),
            (values, other) => boxes.Subtract(values, other) is { Count: 0 },
            (pattern, self) => pattern switch
            {
                ComparisonPattern => constants.Read(pattern) is { } constant ? [[constant, null]] : null,
                TypeTestPattern test => Tests(test, structure) ? MatchedValues.Tested(test, self) : null,
                PropertyPattern { IsFailed: false, Subpatterns.Count: 0, TypeTest: { } test } => Tests(test, structure) ? MatchedValues.Tested(test, self) : null,
                _ => shape.Read(pattern) is not { } part ? null : shape.IsEmpty(part) ? [] : [[null, part]],
            }).Erased();

        return nullable && IsReference(structure) ? WithNull(space) : space;
    }

    private static ValueAlgebra<object> Constants()
    {
        return new ValueAlgebra<Texts>(
            new Texts([], IsComplement: true), new Texts([], IsComplement: false),
            (left, right) => left.And(right), (left, right) => left.Not().And(right.Not()).Not(), values => values.Not(),
            (values, other) => values.And(other.Not()) is { IsComplement: false, Named.IsEmpty: true },
            (pattern, _) => pattern is ComparisonPattern { Kind: ComparisonKind.Equal, Bound: var bound } && LiteralValue.Of(bound) is { Value: string text }
                ? new Texts([text], IsComplement: false)
                : null).Erased();
    }

    private sealed record Texts(ImmutableHashSet<string> Named, bool IsComplement)
    {
        public Texts Not()
        {
            return this with { IsComplement = !IsComplement };
        }

        public Texts And(Texts other)
        {
            return (IsComplement, other.IsComplement) switch
            {
                (false, false) => new Texts(Named.Intersect(other.Named), IsComplement: false),
                (false, true) => new Texts(Named.Except(other.Named), IsComplement: false),
                (true, false) => new Texts(other.Named.Except(Named), IsComplement: false),
                _ => new Texts(Named.Union(other.Named), IsComplement: true),
            };
        }
    }
}