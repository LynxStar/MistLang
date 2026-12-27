using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal sealed class ChoicePlan(GuardedValue choice)
{
    public Expression Guard => choice.Guard;
    public bool AlwaysPresent => choice.AlwaysPresent;
    public bool Unit => choice.Negative == GuardResult.Skip;

    public (T Positive, T Negative) Logical<T>(Func<bool, T> constant, Func<Expression, T> read)
    {
        T arm(GuardResult result)
        {
            return result switch
            {
                GuardResult.Read => read(choice.Alternative!),
                GuardResult.True => constant(true),
                GuardResult.False => constant(false),
                _ => throw new InvalidOperationException("Expected a logical result."),
            };
        }

        return (arm(choice.Positive), arm(choice.Negative));
    }

    public (T Positive, T Negative) Presence<T>(Func<T> open, Func<Expression?, T> missing)
    {
        T arm(GuardResult result)
        {
            return result switch
            {
                GuardResult.Access or GuardResult.Payload or GuardResult.Format => open(),
                GuardResult.Read => missing(choice.Alternative),
                GuardResult.Absent or GuardResult.Skip or GuardResult.AbsentText => missing(null),
                _ => throw new InvalidOperationException("Expected a presence guard."),
            };
        }

        return (arm(choice.Positive), arm(choice.Negative));
    }
}

internal sealed partial class BodyContent
{
    public ChoicePlan? Choice(Expression site)
    {
        return content.Of(site).Choice is { } choice ? new(choice) : null;
    }

    public ChoicePlan? Formatting(Expression site)
    {
        return content.Formatting(site) is { } choice ? new(choice) : null;
    }
}