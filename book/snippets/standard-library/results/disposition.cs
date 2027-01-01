#nullable enable annotations
using Console = System.Console;
namespace ResultDispositionExample;
public class Program
{
    public static ResultʹOwnedʹUnrestricted_Of_Void_And_String Save(string name)
    {
        if ((name == ""))
        {
            return new ResultʹOwnedʹUnrestricted_Of_Void_And_String(false, "Standard.String", ((object)"a document needs a name"));
        }
        Console.WriteLine(("saved " + name));
        return new ResultʹOwnedʹUnrestricted_Of_Void_And_String(true, "Standard.Void", default(object));
    }
    public static ResultʹOwnedʹUnrestricted_Of_Void_And_String SaveBoth(string first, string second)
    {
        ResultʹOwnedʹUnrestricted_Of_Void_And_String t2 = Program.Save(first);
        if (t2.Success)
        {
        }
        else
        {
            return new ResultʹOwnedʹUnrestricted_Of_Void_And_String(false, "Standard.String", ((object)((string)t2.Payload)));
        }
        return Program.Save(second);
    }
    public static void Main()
    {
        Program.Save("");
        ResultʹOwnedʹUnrestricted_Of_Void_And_String outcome = Program.SaveBoth("draft", "");
        string reason = default(string);
        {
            string t1 = ((string)outcome.Payload);
            bool t2 = (t1 is not null);
            if (t2)
            {
                reason = t1;
                Console.WriteLine(("not saved: " + reason));
            }
        }
    }
}
