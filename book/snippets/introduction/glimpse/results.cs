using Standard;

namespace Percentages;

public class Program
{
    public static ResultʹOwnedʹUnrestricted__Percent__Standard_Error AsPercent(int x)
    {
        {
            if (x is int and >= 0 and <= 100 and var p)
            {
                return ResultʹOwnedʹUnrestricted__Percent__Standard_Error.Success(p);
            }
        }
        return ResultʹOwnedʹUnrestricted__Percent__Standard_Error.Failure(new Error("Expected 0 through 100"));
    }

    public static ResultʹOwnedʹUnrestricted__Standard_String__Standard_Error Format(int x)
    {
        var __e1 = AsPercent(x);
        if (!__e1.IsSuccess)
        {
            return ResultʹOwnedʹUnrestricted__Standard_String__Standard_Error.Failure(__e1.Value.AsError);
        }
        int value = __e1.Value.AsInt32;
        return ResultʹOwnedʹUnrestricted__Standard_String__Standard_Error.Success(System.FormattableString.Invariant($"{value}%"));
    }

    public static void Show(int x)
    {
        System.Console.WriteLine(Format(x).Value switch { { AsStringOrNull: string text } => text, { AsErrorOrNull: Error error } => error.Message });
    }

    public static void Main()
    {
        Show(0);
        Show(101);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
