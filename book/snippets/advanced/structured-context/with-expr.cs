#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Locale installed = new Locale("en-US");
        Locale t1 = MistContext.slot0.Value;
        MistContext.slot0.Value = installed;
        try
        {
            string result = Consumers.GetLocale();
            Console.WriteLine(result);
        }
        finally
        {
            MistContext.slot0.Value = t1;
        }
    }
}

#nullable enable annotations
namespace Snippet;
public struct Locale
{
    public string Language;
    public Locale(string language)
    {
        this.Language = language;
    }
}

#nullable enable annotations
namespace Snippet;
public class Consumers
{
    public static string GetLocale()
    {
        Locale loc = MistContext.slot0.Value;
        return loc.Language;
    }
}
