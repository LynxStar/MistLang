using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.ProgramAnalysis.Ownership;

internal static partial class UsesTable
{
    private static Row[] Patterns()
    {
        return
        [
            Row.Unwritten<IsPatternExpression>(),
            Row.Unwritten<TypeTestPattern>(),
            Row.Unwritten<CatchAllPattern>(),
            Row.Unwritten<PropertyPattern>(),
            Row.Unwritten<PropertySubpattern>(),
            Row.Unwritten<TuplePattern>(),
            Row.Unwritten<TupleElement>(),
            Row.Unwritten<ListPattern>(),
            Row.Unwritten<ListPatternElement>(),
            Row.Unwritten<ComparisonPattern>(),
            Row.Unwritten<RegexPattern>(),
            Row.Unwritten<ConjunctionPattern>(),
            Row.Unwritten<DisjunctionPattern>(),
            Row.Unwritten<NegatedPattern>(),
        ];
    }
}