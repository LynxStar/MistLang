using Standard;

namespace BookingExample;

public class Program
{
    public static Result__Standard_Int32__Standard_String SeatsLeft(int available, int requested)
    {
        if (requested <= 0)
        {
            return Result__Standard_Int32__Standard_String.Failure("Request at least one seat");
        }
        if (requested > available)
        {
            return Result__Standard_Int32__Standard_String.Failure("Not enough seats");
        }
        return Result__Standard_Int32__Standard_String.Success(available - requested);
    }

    public static Result__Standard_String__Standard_String Confirm(int available, int requested)
    {
        var __e1 = (SeatsLeft(available, requested)).Inspect();
        if (__e1.IsTuple_2_Boolean_String)
        {
            return Result__Standard_String__Standard_String.Failure(__e1.AsTuple_2_Boolean_String.Item2);
        }
        int left = __e1.AsTuple_2_Boolean_Int32.Item2;
        string text = System.FormattableString.Invariant($"Booked {requested}, {left} left");
        return Result__Standard_String__Standard_String.Success(TExtensions_Result_0.AsSuccess<string>(text).Payload);
    }

    public static void Show(int requested)
    {
        Result__Standard_String__Standard_String outcome = Confirm(5, requested);
        System.Console.WriteLine(outcome.Inspect() switch { { AsTuple_2_Boolean_True_EqTrue_StringOrNull: (true, var receipt) } => receipt, { AsTuple_2_Boolean_False_EqFalse_StringOrNull: (false, var why) } => $"Declined: {why}" });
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
