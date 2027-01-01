#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        ResultʹOwnedʹUnrestricted_Of_Void_And_String Save(string name)
        {
            if ((name == ""))
            {
                return new ResultʹOwnedʹUnrestricted_Of_Void_And_String(false, "Standard.String", ((object)"a document needs a name"));
            }
            return new ResultʹOwnedʹUnrestricted_Of_Void_And_String(true, "Standard.Void", default(object));
        }
        Console.WriteLine(("named: " + MistText.Format(Save("notes").Success)));
        Console.WriteLine(("unnamed: " + MistText.Format(Save("").Success)));
        return 0;
    }
}
