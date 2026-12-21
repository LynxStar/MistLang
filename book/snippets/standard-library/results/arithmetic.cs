using Standard;

namespace ResultArithmeticExample;

public class Program
{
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
        int proven = 20 / 4;
        decimal rounded = 1m / 3m;
        ResultʹOwnedʹUnrestricted__Standard_Int32__Standard_DivisionError uncertain = Scaled(20, 0, 3);
        string description = uncertain.Value switch { { AsInt32OrNull: int value } => System.FormattableString.Invariant($"success={value}"), { AsDivisionErrorOrNull: DivisionError error } => error.Message };
        System.Console.WriteLine(System.FormattableString.Invariant($"{proven}; {rounded}; {description}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
