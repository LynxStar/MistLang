using Standard;

namespace DivisionExample;

public class Program
{
    public static Result__Standard_Int32__Standard_DivisionError PerPerson(int total, int people)
    {
        return ResultArithmetic.DivideChecked(total, people);
    }

    public static int Split(int total, int people)
    {
        return total / people;
    }

    public static Result__Standard_Int32__Standard_DivisionError Scaled(int x, int y, int scale)
    {
        var __e1 = (MistIntrinsics.Int32_op_Multiply__Standard_DivisionError(ResultArithmetic.DivideChecked(x, y), scale)).Inspect();
        if (__e1.IsTuple_2_Boolean_DivisionError)
        {
            return Result__Standard_Int32__Standard_DivisionError.Failure(__e1.AsTuple_2_Boolean_DivisionError.Item2);
        }
        return Result__Standard_Int32__Standard_DivisionError.Success(__e1.AsTuple_2_Boolean_Int32.Item2);
    }

    public static void Main()
    {
        System.Console.WriteLine(Split(20, 4).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Result__Standard_Int32__Standard_DivisionError a = PerPerson(20, 0);
        System.Console.WriteLine(a.Inspect().AsTuple_2_Boolean_DivisionErrorOrNull is (false, var error));
        Result__Standard_Int32__Standard_DivisionError b = Scaled(20, 4, 3);
        {
            if (b.Inspect().AsTuple_2_Boolean_Int32OrNull is (true, var value))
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
