using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Meeting = Mist.ProgramModel.Construction.Binding.ExtensionReadings.Meeting;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// What each lambda of a body bound to, for the trials made while another lambda is tried. Every candidate around a
/// lambda tries it again, so lambdas nested n deep in overloaded calls would be tried 2^n times. A trial depends on
/// what the candidate gives the lambda and on the locals its text names, which is what an answer is kept under. A
/// trial that no other holds is always made anew: its scope is the one the program goes on in, and what the lambda's
/// body writes has to end a narrowing there.
/// </summary>
internal sealed class LambdaReadings
{
    private readonly Dictionary<Meeting, Reading> readings = [];
    private readonly Dictionary<LambdaExpressionNode, IReadOnlySet<string>?> named = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LambdaExpressionNode, Func<TuplePositionType, IMistType>> typings = new(ReferenceEqualityComparer.Instance);
    private bool isTrying;

    public bool IsTrying => isTrying;

    internal sealed record Reading(Expression Bound, bool Failed)
    {
        public bool WantedFlags { get; init; }

        public bool WantedEnums { get; init; }
    }

    public void TypeResult(LambdaExpressionNode lambda, Func<TuplePositionType, IMistType>? read)
    {
        _ = typings.Remove(lambda);
        if(read is not null)
        {
            typings.Add(lambda, read);
        }
    }

    public Func<TuplePositionType, IMistType>? TypingOf(LambdaExpressionNode lambda)
    {
        return typings.GetValueOrDefault(lambda);
    }

    public Reading Try(LambdaExpressionNode lambda, IReadOnlyList<IMistType?> given, bool isTarget, BindingContext ctx, Func<Reading> bind)
    {
        if(!isTrying)
        {
            isTrying = true;

            try
            {
                return ctx.IndexReadings.Trying(bind, followed: false);
            }
            finally
            {
                isTrying = false;
            }
        }

        var meeting = At(lambda, given, isTarget, ctx);

        if(!readings.TryGetValue(meeting, out var reading))
        {
            var wanted = (ctx.Flags.WasWanted, ctx.Enums.WasWanted);
            (ctx.Flags.WasWanted, ctx.Enums.WasWanted) = (false, false);
            reading = ctx.IndexReadings.Trying(bind, followed: false) with { WantedFlags = ctx.Flags.WasWanted, WantedEnums = ctx.Enums.WasWanted };
            (ctx.Flags.WasWanted, ctx.Enums.WasWanted) = wanted;
            readings.Add(meeting, reading);
        }

        ctx.Flags.WasWanted |= reading.WantedFlags;
        ctx.Enums.WasWanted |= reading.WantedEnums;
        return reading;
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
            lambda, TypingOf(lambda), isTarget, given.Count, .. given, ctx.EnclosingMethod, ctx.IsAsyncContext, ctx.ExitCodeType, ctx.SettledMethodGroup,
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