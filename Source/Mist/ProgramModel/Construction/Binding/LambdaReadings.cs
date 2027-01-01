using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Meeting = Mist.ProgramModel.Construction.Binding.ExtensionReadings.Meeting;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// What each lambda of a body bound to, for the trials made while another lambda is tried. Every candidate around a
/// lambda tries it again, so lambdas nested n deep in overloaded calls would be tried 2^n times. A trial depends on
/// what the candidate gives the lambda, on the locals its text names and on the state of the binding around it, which
/// is what an answer is kept under. A trial outside another lambda trial always uses the current scope and its own symbols.
/// </summary>
internal sealed class LambdaReadings
{
    private readonly Dictionary<Meeting, Reading> readings = [];
    private readonly Dictionary<LambdaExpressionNode, IReadOnlySet<string>?> named = new(ReferenceEqualityComparer.Instance);

    internal sealed record Reading(Expression Bound, bool Failed, BindingRequests Requests)
    {
        public void Deconstruct(out Expression bound, out bool failed)
        {
            bound = Bound;
            failed = Failed;
        }
    }

    public Reading Try(
        LambdaExpressionNode lambda, IReadOnlyList<IMistType?> given, bool isTarget, BindingContext ctx,
        BuilderContext context, Func<BindingContext, BuilderContext, Expression> bind)
    {
        if(!context.ProgramModel.Records.IsProbing(this))
        {
            return attempt();
        }

        var meeting = At(lambda, given, isTarget, ctx);
        if(!readings.TryGetValue(meeting, out var reading))
        {
            reading = attempt();
            readings.Add(meeting, reading);
        }
        else
        {
            reading.Requests.Relay(ctx);
        }

        return reading;

        Reading attempt()
        {
            var trial = ctx.Attempt(context, bind, probeOwner: this);
            return new Reading(trial.Bound, trial.Failed || trial.Bound is ErrorExpression, trial.Requests);
        }
    }

    private Meeting At(LambdaExpressionNode lambda, IReadOnlyList<IMistType?> given, bool isTarget, BindingContext ctx)
    {
        if(!named.TryGetValue(lambda, out var names))
        {
            names = Meeting.Words(lambda);
            named.Add(lambda, names);
        }

        List<object?> met =
        [
            lambda, isTarget, given.Count, .. given, ctx.EnclosingMethod, ctx.IsAsyncContext, ctx.ExitCodeType, ctx.SettledMethodGroup,
            ctx.IsErrorPattern, ctx.ResultMatch, ctx.Flags.IsWithheld, ctx.Flags.IsSecondChoice, ctx.Enums.IsWithheld,
        ];

        foreach(var local in Meeting.Visible(names, ctx.Scope))
        {
            met.AddRange([local.Name, local.Type, local.IsFailed, local.TypeIsFailed, BodyScope.NarrowedIn(ctx.Scope, local), OperandFacts.FactFor(ctx, ctx.Scope, local)]);
            met.Add(ctx.IntegerConstants.TryGetValue(local, out var constant) ? constant : null);
            met.AddRange(DecimalOperandFacts.Held(ctx, ctx.Scope, local));
        }

        return new Meeting(met);
    }
}