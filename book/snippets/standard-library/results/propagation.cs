using Standard;

namespace ResultExample;

public class Program
{
    public static ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_Error Read(bool fail)
    {
        if (fail)
        {
            return ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_Error.Failure(new Error("read failed"));
        }
        return ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_Error.Success(41);
    }

    public static ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_Error Next(bool fail)
    {
        var __e1 = Read(fail);
        if (!__e1.IsSuccess)
        {
            return ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_Error.Failure(__e1.Value.AsError);
        }
        return ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_Error.Success(__e1.Value.AsInt32 + 1);
    }

    public static void Main()
    {
        System.Console.WriteLine(Next(false).Value switch { { AsInt32OrNull: int value } => System.FormattableString.Invariant($"value={value}"), { AsErrorOrNull: Error error } => error.Message });
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
