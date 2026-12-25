using Standard;

namespace ResultDispositionExample;

public class Program
{
    public static ResultʹOwnedʹUnrestricted__Standard_Void__Standard_String Save(string name)
    {
        if (name == "")
        {
            return ResultʹOwnedʹUnrestricted__Standard_Void__Standard_String.Failure("a document needs a name");
        }
        System.Console.WriteLine($"saved {name}");
        return ResultʹOwnedʹUnrestricted__Standard_Void__Standard_String.Success(Void.Instance);
    }

    public static ResultʹOwnedʹUnrestricted__Standard_Void__Standard_String SaveBoth(string first, string second)
    {
        var __e1 = Save(first);
        if (!__e1.IsSuccess)
        {
            return ResultʹOwnedʹUnrestricted__Standard_Void__Standard_String.Failure(((string)__e1.Value));
        }
        return Save(second);
    }

    public static void Main()
    {
        Save("");
        ResultʹOwnedʹUnrestricted__Standard_Void__Standard_String outcome = SaveBoth("draft", "");
        {
            if (outcome.Value is string reason)
            {
                System.Console.WriteLine($"not saved: {reason}");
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
