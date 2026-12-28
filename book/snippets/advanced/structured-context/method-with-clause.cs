#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        string name = "alpha";
        string t1 = MistContext.slot0.Value;
        MistContext.slot0.Value = name;
        try
        {
            int count = 5;
            int t2 = MistContext.slot1.Value;
            MistContext.slot1.Value = count;
            try
            {
                string result = Service.Describe();
                Console.WriteLine(result);
            }
            finally
            {
                MistContext.slot1.Value = t2;
            }
        }
        finally
        {
            MistContext.slot0.Value = t1;
        }
    }
}

#nullable enable annotations
namespace Snippet;
public class Service
{
    public static string Describe()
    {
        string name = MistContext.slot0.Value;
        int count = MistContext.slot1.Value;
        string t1 = name;
        string t2 = MistText.Format(count);
        return ((("name=" + t1) + ", count=") + t2);
    }
}
