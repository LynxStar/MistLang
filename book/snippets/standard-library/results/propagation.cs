#nullable enable annotations
using Console = System.Console;
namespace ResultExample;
public class Program
{
    public static ResultʹOwnedʹUnrestricted_Of_Int32_And_Error Read(bool fail)
    {
        if (fail)
        {
            return new ResultʹOwnedʹUnrestricted_Of_Int32_And_Error(false, "Standard.Error", ((object)new Standard.Error("read failed")));
        }
        return new ResultʹOwnedʹUnrestricted_Of_Int32_And_Error(true, "Standard.Int32", ((object)41));
    }
    public static ResultʹOwnedʹUnrestricted_Of_Int32_And_Error Next(bool fail)
    {
        ResultʹOwnedʹUnrestricted_Of_Int32_And_Error t2 = Program.Read(fail);
        if (t2.Success)
        {
        }
        else
        {
            return new ResultʹOwnedʹUnrestricted_Of_Int32_And_Error(false, "Standard.Error", ((object)((Standard.Error)t2.Payload)));
        }
        return new ResultʹOwnedʹUnrestricted_Of_Int32_And_Error(true, "Standard.Int32", ((object)(((int)t2.Payload) + 1)));
    }
    public static void Main()
    {
        int value = default(int);
        Standard.Error error = default(Standard.Error);
        ResultʹOwnedʹUnrestricted_Of_Int32_And_Error t1 = Program.Next(false);
        Union_Error_Int32 t2 = new Union_Error_Int32(t1.Tag, t1.Payload);
        string t3;
        bool t4 = (t2.Payload is int);
        if (t4)
        {
            value = ((int)t2.Payload);
            t3 = ("value=" + MistText.Format(value));
        }
        else
        {
            bool t8 = (t2.Payload is Standard.Error);
            if (t8)
            {
                error = ((Standard.Error)t2.Payload);
                t3 = error.__storage_Message;
            }
            else
            {
                throw new System.Diagnostics.UnreachableException();
            }
        }
        Console.WriteLine(t3);
    }
}
