using Standard;

namespace OptionalSuccessExample;

public class Person
{
    public string Name;

    public Person(string name)
    {
        this.Name = "";
        this.Name = name;
    }
}

public class Program
{
    public static ResultʹOwnedʹUnrestricted__OptionalSuccessExample_Person___Standard_Void__Standard_Error Find(int id)
    {
        if (id < 0)
        {
            return ResultʹOwnedʹUnrestricted__OptionalSuccessExample_Person___Standard_Void__Standard_Error.Failure(new Error("invalid id"));
        }
        if (id == 0)
        {
            return ResultʹOwnedʹUnrestricted__OptionalSuccessExample_Person___Standard_Void__Standard_Error.Success(null);
        }
        return ResultʹOwnedʹUnrestricted__OptionalSuccessExample_Person___Standard_Void__Standard_Error.Success(new Person("Ada"));
    }

    public static ResultʹOwnedʹUnrestricted__Standard_String__Standard_Error Greeting(int id)
    {
        var __e1 = Find(id);
        if (!__e1.IsSuccess)
        {
            return ResultʹOwnedʹUnrestricted__Standard_String__Standard_Error.Failure(__e1.Value.AsError);
        }
        string name = (__e1.Value.IsPerson ? (Person?)__e1.Value.AsPerson : (Person?)null)?.Name ?? "nobody";
        return ResultʹOwnedʹUnrestricted__Standard_String__Standard_Error.Success($"Hello, {name}");
    }

    public static void Main()
    {
        for (int id = 1; id >= -1; id = id - 1)
        {
            System.Console.WriteLine(Greeting(id).Value switch { { AsStringOrNull: string text } => text, { AsErrorOrNull: Error error } => error.Message });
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
