using Standard;

namespace DivisionExample;

public class Program
{
    public static ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_DivisionError PerPerson(int total, int people)
    {
        return ResultArithmetic.DivideChecked(total, people);
    }

    public static int Split(int total, int people)
    {
        return total / people;
    }

    public static ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_DivisionError Scaled(int x, int y, int scale)
    {
        var __e1 = MistIntrinsics.Int32_op_Multiply__Standard_DivisionError(ResultArithmetic.DivideChecked(x, y), scale);
        if (!__e1.IsSuccess)
        {
            return ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_DivisionError.Failure(__e1.Value.AsDivisionError);
        }
        return ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_DivisionError.Success(__e1.Value.AsInt32);
    }

    public static void Main()
    {
        System.Console.WriteLine(Split(20, 4).ToString(System.Globalization.CultureInfo.InvariantCulture));
        ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_DivisionError a = PerPerson(20, 0);
        System.Console.WriteLine(a.Value.AsDivisionErrorOrNull is DivisionError error);
        ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_DivisionError b = Scaled(20, 4, 3);
        {
            if (b.Value.AsInt32OrNull is int value)
            {
                System.Console.WriteLine(value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
