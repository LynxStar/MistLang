using Standard;

namespace BookingExample;

public class Program
{
    public static ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_String SeatsLeft(int available, int requested)
    {
        if (requested <= 0)
        {
            return ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_String.Failure("Request at least one seat");
        }
        if (requested > available)
        {
            return ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_String.Failure("Not enough seats");
        }
        return ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_String.Success(available - requested);
    }

    public static ResultʹOwnedʹUnrestricted__Standard_String__Standard_String Confirm(int available, int requested)
    {
        var __e1 = SeatsLeft(available, requested);
        if (!__e1.IsSuccess)
        {
            return ResultʹOwnedʹUnrestricted__Standard_String__Standard_String.Failure(__e1.Value.AsString);
        }
        int left = __e1.Value.AsInt32;
        string text = System.FormattableString.Invariant($"Booked {requested}, {left} left");
        return ResultʹOwnedʹUnrestricted__Standard_String__Standard_String.Success(TExtensions_Result_0.AsSuccess<string>(text).Payload);
    }

    public static void Show(int requested)
    {
        ResultʹOwnedʹUnrestricted__Standard_String__Standard_String outcome = Confirm(5, requested);
        {
            if (outcome.Value is string text)
            {
                if (outcome.IsSuccess)
                {
                    System.Console.WriteLine(text);
                    return;
                }
                System.Console.WriteLine($"Declined: {text}");
            }
        }
    }

    public static void Main()
    {
        Show(2);
        Show(6);
        Show(0);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
