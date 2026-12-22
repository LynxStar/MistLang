using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// The call a chain clause makes stands at no node of the model, so the lifetime rules that read a call --
/// what it is lent, what it takes -- are handed this one: the chain's own arguments bound to the constructor
/// they reach. Null where the chain passes nothing, which leaves nothing to lend or to hold.
/// </summary>
internal static class ChainCalls
{
    public static NewExpression? Of(Constructor constructor)
    {
        return constructor is { ChainedConstructor: { DeclaringType: { } constructed } chained, ChainArgumentsList: [var first, ..] arguments }
            ? new NewExpression(first.Node, constructed, arguments, chained, [], constructor.ChainParameterTypes) { WrittenRef = constructor.ChainWrittenRef }
            : null;
    }
}