#nullable enable annotations
using Console = System.Console;
namespace DivisionExample;
public class Program
{
    public static ResultʹOwnedʹUnrestricted_Of_Int32_And_DivisionError PerPerson(int total, int people)
    {
        return Standard.ResultArithmetic.DivideChecked(total, people);
    }
    public static int Split(int total, int people)
    {
        return (total / people);
    }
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
        int t1 = ((int)4);
        Console.WriteLine(MistText.Format(((object)Program.Split(20, t1))));
        ResultʹOwnedʹUnrestricted_Of_Int32_And_DivisionError a = Program.PerPerson(20, 0);
        Standard.DivisionError error = default(Standard.DivisionError);
        Union_DivisionError_Int32 t4 = new Union_DivisionError_Int32(a.Tag, a.Payload);
        bool t5 = (t4.Payload is Standard.DivisionError);
        if (t5)
        {
            error = ((Standard.DivisionError)t4.Payload);
        }
        Console.WriteLine(MistText.Format(((object)t5)));
        ResultʹOwnedʹUnrestricted_Of_Int32_And_DivisionError b = Program.Scaled(20, 4, 3);
        int value = default(int);
        {
            Union_DivisionError_Int32 t8 = new Union_DivisionError_Int32(b.Tag, b.Payload);
            bool t9 = (t8.Payload is int);
            if (t9)
            {
                value = ((int)t8.Payload);
                Console.WriteLine(MistText.Format(((object)value)));
            }
        }
    }
}
