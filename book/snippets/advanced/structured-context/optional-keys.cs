#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static string Required()
    {
        string s = MistContext.slot0.Value;
        return s;
    }
    public static string? Optional()
    {
        string s = MistContext.slot1.Value;
        return s;
    }
    public static void Main()
    {
        string installed = "outer";
        string t1 = MistContext.slot0.Value;
        MistContext.slot0.Value = installed;
        try
        {
            string absent = default(string);
            {
                string installed_1 = absent;
                string t2 = MistContext.slot1.Value;
                MistContext.slot1.Value = installed_1;
                try
                {
                    Console.WriteLine(Program.Required());
                    string t4 = Program.Optional();
                    Console.WriteLine(((t4 is not null) ? t4 : "absent"));
                    string present = "inner";
                    {
                        string installed_2 = present;
                        string t8 = MistContext.slot1.Value;
                        MistContext.slot1.Value = installed_2;
                        try
                        {
                            Console.WriteLine(MistText.Format(((object)Program.Optional())));
                        }
                        finally
                        {
                            MistContext.slot1.Value = t8;
                        }
                    }
                    string t11 = Program.Optional();
                    Console.WriteLine(((t11 is not null) ? t11 : "absent"));
                }
                finally
                {
                    MistContext.slot1.Value = t2;
                }
            }
            Console.WriteLine(Program.Required());
        }
        finally
        {
            MistContext.slot0.Value = t1;
        }
    }
}
