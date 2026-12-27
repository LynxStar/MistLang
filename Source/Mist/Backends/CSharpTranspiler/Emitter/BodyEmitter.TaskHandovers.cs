using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static ImmutableDictionary<Expression, Handover>? handovers;

    private static HandoverScope EnterHandovers(Method method)
    {
        var entered = new HandoverScope();
        handovers = (handovers ?? ImmutableDictionary.Create<Expression, Handover>(ReferenceEqualityComparer.Instance)).SetItems(TaskHandovers.RecordedIn(EmissionFlow.Graphs, method));
        return entered;
    }

    /// <summary>
    /// The record a task's mention makes: that this body handed it on, or, where a call may hand it on, that nothing has
    /// yet. A task a call returned is its receiver's to pass on again, so a record of that return no longer counts.
    /// </summary>
    private static string? RecordsHandover(Expression expression)
    {
        return handovers?.TryGetValue(expression, out var handover) == true ? TaskHandovers.MayBeTask(TypeNameEmitter.Closed(expression.Type)) ? handover.ToString() : null
            : LifetimeLowering.Active.MayHandOn(expression) ? "Passed" : null;
    }

    private sealed class HandoverScope : IDisposable
    {
        private readonly ImmutableDictionary<Expression, Handover>? outer = handovers;

        public void Dispose()
        {
            handovers = outer;
        }
    }
}