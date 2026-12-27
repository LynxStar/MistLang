using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal readonly record struct ExitSchedule(bool CanFail, IReadOnlyList<(object Owner, OwnershipState State)> Holdings);

internal partial interface IReleaseDuties
{
    ExitSchedule ExitAt(object? site);

    ExitSchedule FailureOf(Operation operation, bool cleanup);
}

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
        if(site is Expression expression)
        {
            var failure = plan.Exits?.Failure(expression);
            return new(plan.CanFail(expression), failure is null ? [] : [.. failure.Select(pair => (pair.Key, State(pair.Value)))]);
        }

        var exit = site is ReturnStatement or BreakStatement ? plan.Exits?.Leaving(site) : null;
        return new(false, exit is null ? [] : [.. exit.Select(pair => (pair.Key, State(pair.Value)))]);
    }
}