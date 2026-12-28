#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int count = 10;
        int t1 = MistContext.slot0.Value;
        MistContext.slot0.Value = count;
        try
        {
            Console.WriteLine(MistText.Format(((object)Consumers.GetInt())));
            {
                int installed = 99;
                int t4 = MistContext.slot0.Value;
                MistContext.slot0.Value = installed;
                try
                {
                    Console.WriteLine(MistText.Format(((object)Consumers.GetInt())));
                }
                finally
                {
                    MistContext.slot0.Value = t4;
                }
            }
            Console.WriteLine(MistText.Format(((object)Consumers.GetInt())));
        }
        finally
        {
            MistContext.slot0.Value = t1;
        }
    }
}

#nullable enable annotations
namespace Snippet;
public class Consumers
{
    public static int GetInt()
    {
        int n = MistContext.slot0.Value;
        return n;
    }
}
