using Mist.ProgramAnalysis.Flow;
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

    public Expression Fallback => choice is { Positive: GuardResult.Payload, Negative: GuardResult.Read }
        ? choice.Alternative! : throw new InvalidOperationException("Expected a coalescing guard.");

    public bool SuppliesAbsence => choice is { Positive: GuardResult.Access, Negative: GuardResult.Absent };
}

internal sealed partial class BodyContent
{
    public ChoicePlan? Choice(Expression site)
    {
        return content.Of(site).Choice is { } choice ? new(choice) : null;
    }
}