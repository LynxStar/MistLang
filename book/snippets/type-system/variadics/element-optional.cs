#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] cmdArgs)
    {
        Pick_Of_Pack_Of_String_And_Int32 numbers = new Pick_Of_Pack_Of_String_And_Int32();
        Pick_Of_Pack_Of_Int32_And_String words = new Pick_Of_Pack_Of_Int32_And_String();
        string t2 = "b";
        words.Second = t2;
        string t4 = numbers.Show();
        string t6 = words.Show();
        Console.WriteLine(((t4 + " ") + t6));
    }
}

#nullable enable annotations
namespace Snippet;
public class Pick_Of_Pack_Of_String_And_Int32
{
    public System.Nullable<int> Second;
    public string Show()
    {
        int kept = default(int);
        {
            System.Nullable<int> t1 = this.Second;
            bool t2 = t1.HasValue;
            if (t2)
            {
                kept = t1.Value;
                return ("kept " + MistText.Format(kept));
            }
        }
        return "none";
    }
}

#nullable enable annotations
namespace Snippet;
public class Pick_Of_Pack_Of_Int32_And_String
{
    public string? Second;
    public string Show()
    {
        string kept = default(string);
        {
            string t1 = this.Second;
            bool t2 = (t1 is not null);
            if (t2)
            {
                kept = t1;
                return ("kept " + kept);
            }
        }
        return "none";
    }
}
