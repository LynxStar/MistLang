#nullable enable annotations
using Console = System.Console;
namespace ResultArithmeticExample;
public class Program
{
    public static ResultʹOwnedʹUnrestricted_Of_Int32_And_DivisionError Scaled(int x, int y, int scale)
    {
        ResultʹOwnedʹUnrestricted_Of_Int32_And_DivisionError t5 = Int32Members.op_Multiply(Standard.ResultArithmetic.DivideChecked(x, y), scale);
        if (t5.Success)
        {
        }
        else
        {
            return new ResultʹOwnedʹUnrestricted_Of_Int32_And_DivisionError(false, "Standard.DivisionError", ((object)((Standard.DivisionError)t5.Payload)));
        }
        return new ResultʹOwnedʹUnrestricted_Of_Int32_And_DivisionError(true, "Standard.Int32", ((object)((int)t5.Payload)));
    }
    public static void Main()
    {
        int proven = (20 / 4);
        decimal rounded = (1M / 3M);
        ResultʹOwnedʹUnrestricted_Of_Int32_And_DivisionError uncertain = Program.Scaled(20, 0, 3);
        int value = default(int);
        Standard.DivisionError error = default(Standard.DivisionError);
        Union_DivisionError_Int32 t1 = new Union_DivisionError_Int32(uncertain.Tag, uncertain.Payload);
        string t2;
        bool t3 = (t1.Payload is int);
        if (t3)
        {
            value = ((int)t1.Payload);
            t2 = ("success=" + MistText.Format(value));
        }
        else
        {
            bool t7 = (t1.Payload is Standard.DivisionError);
            if (t7)
            {
                error = ((Standard.DivisionError)t1.Payload);
                t2 = error.__storage_Message;
            }
            else
            {
                throw new System.Diagnostics.UnreachableException();
            }
        }
        string description = t2;
        string t10 = MistText.Format(proven);
        string t11 = MistText.Format(rounded);
        string t12 = description;
        Console.WriteLine(((((t10 + "; ") + t11) + "; ") + t12));
    }
}
