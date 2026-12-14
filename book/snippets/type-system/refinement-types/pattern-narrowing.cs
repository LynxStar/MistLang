using global::Standard;

namespace Snippet;

public class Program
{
    public static void Narrow(int x)
    {
        if (x >= 18)
        {
            int narrowed = x;
            global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Narrowed to AdultAge: {narrowed}"));
        }
    }

    public static void Validate(int userInput)
    {
        {
            if (userInput is int and >= 21 and var validAge)
            {
                global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Valid drinking age: {validAge}"));
            }
        }
    }

    public static void Main(string[] args)
    {
        Narrow(25);
        Validate(21);
        int age = 30;
        int baseValue = age;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Widened to int: {baseValue}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
