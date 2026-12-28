#nullable enable annotations
using Console = System.Console;
namespace FrameworkReference;
public class Program
{
    public static void Main(string[] args)
    {
        Microsoft.AspNetCore.Http.QueryString qs = new Microsoft.AspNetCore.Http.QueryString("?page=1");
        string t1 = qs.Value;
        Console.WriteLine(("query=" + ((t1 is not null) ? t1 : "Void")));
        Console.WriteLine(("hasValue=" + MistText.Format(qs.HasValue)));
    }
}
