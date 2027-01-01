using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter.Facts;

internal readonly record struct ExitSchedule(bool CanFail, IEnumerable<KeyValuePair<object, Holding>> Holdings);

internal sealed partial class ReleaseDuties
{
    public ExitSchedule FailureOf(Operation operation, bool cleanup)
    {
        if(!cleanup && operation is Call { Origin: InvocationExpression or UnaryExpression or BinaryExpression or CastExpression or ImplicitConversionExpression }
            or Invoke { Origin: InvocationExpression } or Construct { Origin: NewExpression } or GetProperty)
        {
            var exit = ExitAt(operation.Origin);
            if(exit.CanFail)
            {
                return exit;
            }
        }

        return new(ProgramFacts.MayThrow(operation), []);
    }

    public ExitSchedule ExitAt(object? site)
    {
        return site is null ? new(false, []) : new(site is Expression expression && plan.CanFail(flowGraphs, expression), lifetimes.AtExit(site));
    }
}