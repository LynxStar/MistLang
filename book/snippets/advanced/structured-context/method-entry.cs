#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main()
    {
        int installed = 7;
        int t1 = MistContext.slot0.Value;
        MistContext.slot0.Value = installed;
        try
        {
            string installed_1 = "context";
            string t2 = MistContext.slot1.Value;
            MistContext.slot1.Value = installed_1;
            try
            {
                Console.WriteLine(StringExtensions_methodentry_0.Describe("x"));
                Reader reader = new Reader();
                IReader view = ((IReader)reader);
                Console.WriteLine(view.Read());
                Console.WriteLine(reader.Read());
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
public interface IReader
{
    public string Read();
}

#nullable enable annotations
namespace Snippet;
public class Reader : IReader
{
    public string Read()
    {
        string s = MistContext.slot1.Value;
        return s;
    }
}
