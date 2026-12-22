using Standard;
using System;

namespace CatchTaskExample;

public class Program
{
    public static async System.Threading.Tasks.Task<ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_Error> DelaySafely(int milliseconds)
    {
        var __e1 = await ((Func<(Func<int, System.Threading.Tasks.Task>, int), System.Threading.Tasks.Task<ResultʹOwnedʹUnrestricted__Standard_Void__System_Exception>>)(async (__e2) =>
{
    try
    {
        await __e2.Item1(__e2.Item2);
        return ResultʹOwnedʹUnrestricted__Standard_Void__System_Exception.Success(Standard.Void.Instance);
    }
    catch (Exception __e3)
    {
        return ResultʹOwnedʹUnrestricted__Standard_Void__System_Exception.Failure(__e3);
    }
}
))((System.Threading.Tasks.Task.Delay, milliseconds));
        if (!__e1.IsSuccess)
        {
            return ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_Error.Failure(((Error)(((Exception)__e1.Value))));
        }
        return ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_Error.Success(1);
    }

    public static async System.Threading.Tasks.Task Main()
    {
        Console.WriteLine((await DelaySafely(0)).Value switch { { AsInt32OrNull: int value } => FormattableString.Invariant($"completed={value}"), { AsErrorOrNull: Error error } => error.Message });
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
