#nullable enable annotations
using Console = System.Console;
namespace Percentages;
public class Program
{
    public static ResultʹOwnedʹUnrestricted_Of_Percent_And_Error AsPercent(int x)
    {
        int p = default(int);
        {
            int t1 = x;
            bool t5;
            if (((t1 >= 0) && (t1 <= 100)))
            {
                p = t1;
                t5 = true;
            }
            else
            {
                t5 = false;
            }
            if (t5)
            {
                return new ResultʹOwnedʹUnrestricted_Of_Percent_And_Error(true, "Standard.Int32", ((object)p));
            }
        }
        return new ResultʹOwnedʹUnrestricted_Of_Percent_And_Error(false, "Standard.Error", ((object)new Standard.Error("Expected 0 through 100")));
    }
    public static ResultʹOwnedʹUnrestricted_Of_String_And_Error Format(int x)
    {
        ResultʹOwnedʹUnrestricted_Of_Percent_And_Error t2 = Program.AsPercent(x);
        if (t2.Success)
        {
        }
        else
        {
            return new ResultʹOwnedʹUnrestricted_Of_String_And_Error(false, "Standard.Error", ((object)((Standard.Error)t2.Payload)));
        }
        int value = ((int)t2.Payload);
        return new ResultʹOwnedʹUnrestricted_Of_String_And_Error(true, "Standard.String", ((object)(MistText.Format(value) + "%")));
    }
    public static void Show(int x)
    {
        string text = default(string);
        Standard.Error error = default(Standard.Error);
        ResultʹOwnedʹUnrestricted_Of_String_And_Error t2 = Program.Format(x);
        Union_Error_String t3 = new Union_Error_String(t2.Tag, t2.Payload);
        string t4;
        bool t5 = (t3.Payload is string);
        if (t5)
        {
            text = ((string)t3.Payload);
            t4 = text;
        }
        else
        {
            bool t7 = (t3.Payload is Standard.Error);
            if (t7)
            {
                error = ((Standard.Error)t3.Payload);
                t4 = error.__storage_Message;
            }
            else
            {
                throw new System.Diagnostics.UnreachableException();
            }
        }
        Console.WriteLine(t4);
    }
    public static void Main()
    {
        Program.Show(0);
        Program.Show(101);
    }
}
