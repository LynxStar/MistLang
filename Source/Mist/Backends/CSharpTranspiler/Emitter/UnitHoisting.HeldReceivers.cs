using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class UnitHoisting
{
    internal static bool IsRefused(Expression location)
    {
        return substitutions?.GetValueOrDefault(location).Refused == true;
    }

    private static Expression? ReturnedLocation(Operand operand)
    {
        var expression = operand.Expression;
        return operand.Reading is not (Reading.Receiver or Reading.Reference) ? null
            : operand.Reading == Reading.Receiver && BodyEmitter.ReturnsLocation(expression) ? expression
            : IsLocation(expression) && !ReadsElementValue(operand) ? Operands(expression).Select(ReturnedLocation).FirstOrDefault(found => found is not null)
            : null;
    }

    private static bool AwaitsPastHeldReceiver(Expression expression)
    {
        if(Substitution(expression) is not null || !BodyEmitter.ContainsAwait(expression))
        {
            return false;
        }

        var target = WrittenTarget(expression);
        var operands = Operands(expression);
        return (target is not null && operands.Exists(operand => ReferenceEquals(operand.Expression, target)))
            || (expression is InvocationExpression && operands is [{ HoldsReceiver: true }, .. var arguments] && arguments.Exists(argument => AwaitsInPlace(argument.Expression)))
            || operands.Exists(operand => AwaitsPastHeldReceiver(operand.Expression));
    }

    private static Expression? WrittenTarget(Expression expression)
    {
        return expression switch
        {
            AssignmentExpression assignment => assignment.Target,
            CompoundAssignmentExpression compound => compound.Target,
            _ => null,
        };
    }

    internal sealed record LateLocation(Expression Location, bool IsWritten)
    {
        public string Name => Location is InvocationExpression call
            ? call.Method?.Name ?? "the called value"
            : StorageLocations.ReturnedReference(Location) ?? "this reference";

        public string Reason => $"{(IsWritten ? "the value written through the reference it returns" : "an argument evaluated after it")} awaits; store that value in a local first";
    }

    private sealed partial class Planner
    {
        private readonly Dictionary<Expression, bool> suspendingReceivers = suspendingReceivers ?? new(ReferenceEqualityComparer.Instance);

        public List<LateLocation> ReachedLate { get; } = [];

        /// <summary>
        /// A held receiver takes the awaits of its arguments ahead of the statement. A reference returned before them cannot be
        /// kept until they finish, and calling for it afterwards would change the order the program is written in.
        /// </summary>
        private LateLocation? LocationAfterHeldAwait(Expression expression, List<Operand> operands)
        {
            if(operands is [{ HoldsReceiver: true, ResumesSelection: true, Expression: var selection }, ..] && BodyEmitter.ReturnedLeaf(selection) is { } leaf)
            {
                return IsRefused(leaf) ? null : new LateLocation(leaf, IsWritten: false);
            }

            var target = WrittenTarget(expression);
            var location = target is InvocationExpression && BodyEmitter.ReturnsLocation(target) ? target : null;
            var before = location is null ? -1 : operands.FindIndex(operand => ReferenceEquals(operand.Expression, location));
            if(location is null)
            {
                before = operands.FindIndex(operand => ReturnedLocation(operand) is not null);
                location = before < 0 || ResumedArgument(expression, operands) > 0 ? null : ReturnedLocation(operands[before]);
            }

            return location is not null && !IsRefused(location) && operands.Skip(before + 1).Any(operand => AwaitsWithHeldReceiver(operand.Expression))
                ? new LateLocation(location, target is not null && AwaitsWithHeldReceiver(operands[^1].Expression))
                : null;
        }

        private bool AwaitsWithHeldReceiver(Expression expression)
        {
            if(Substitution(expression) is not null)
            {
                return false;
            }

            var operands = Operands(expression);
            var resumed = ResumedArgument(expression, operands);
            return SuspendsHeldReceiver(expression) || operands.Where((_, i) => i != resumed).Any(operand => AwaitsWithHeldReceiver(operand.Expression));
        }

        private static int ResumedArgument(Expression expression, List<Operand> operands)
        {
            return operands.Count > 0 && HasRefReturningReceiver(operands[0]) && ArgumentCloneBoundary(expression, operands) >= 0
                ? operands.FindLastIndex(operand => BodyEmitter.ContainsAwait(operand.Expression))
                : -1;
        }

        private bool HasSuspendingConditionalCall(Expression expression)
        {
            return Substitution(expression) is null
                && (SuspendsFlagChange(expression) || SuspendsHeldReceiver(expression)
                    || (expression is InvocationExpression call && BodyEmitter.SequencesConditionalArguments(call))
                    || Operands(expression).Any(operand => HasSuspendingConditionalCall(operand.Expression)));
        }

        private bool SuspendsHeldReceiver(Expression expression)
        {
            if(expression is not InvocationExpression)
            {
                return false;
            }

            if(!suspendingReceivers.TryGetValue(expression, out var suspends))
            {
                if(Operands(expression) is [{ HoldsReceiver: true }, .. var arguments])
                {
                    var planner = new Planner(null, branchTaken: false, suspendingReceivers);
                    _ = planner.VisitAll(arguments);
                    suspends = arguments.Exists(argument => AwaitsInPlace(argument.Expression, planner.Steps));
                }

                suspendingReceivers[expression] = suspends;
            }

            return suspends;
        }
    }
}