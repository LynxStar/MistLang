using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Content;

internal enum OperandUse
{
    Read,
    Format,
    Text,
    Capture,
    Allocate,
    Stamp,
    StoreElement,
}

// Each occurrence requires normal completion of the whole prefix, including its conversion or store.
internal sealed record OperandAction(OperandUse Use, object Source, IMistType? Target = null, int? Position = null);

internal enum GuardResult
{
    True,
    False,
    Read,
    Payload,
    Format,
    AbsentText,
    Access,
    Absent,
    Skip,
}

internal sealed record GuardedValue(Expression Guard, GuardResult Positive, GuardResult Negative, Expression? Alternative = null, bool AlwaysPresent = false)
{
    public (T Positive, T Negative) Logical<T>(Func<bool, T> constant, Func<Expression, T> read)
    {
        T arm(GuardResult result)
        {
            return result switch
            {
                GuardResult.Read => read(Alternative!),
                GuardResult.True => constant(true),
                GuardResult.False => constant(false),
                _ => throw new InvalidOperationException("Expected a logical result."),
            };
        }

        return (arm(Positive), arm(Negative));
    }

    public (T Positive, T Negative) Presence<T>(Func<T> open, Func<Expression?, T> missing)
    {
        T arm(GuardResult result)
        {
            return result switch
            {
                GuardResult.Access or GuardResult.Payload or GuardResult.Format => open(),
                GuardResult.Read => missing(Alternative),
                GuardResult.Absent or GuardResult.Skip or GuardResult.AbsentText => missing(null),
                _ => throw new InvalidOperationException("Expected a presence guard."),
            };
        }

        return (arm(Positive), arm(Negative));
    }
}