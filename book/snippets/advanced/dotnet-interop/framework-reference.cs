using global::Standard;

namespace FrameworkReference;

public class Program
{
    public static void Main(string[] args)
    {
        global::Microsoft.AspNetCore.Http.QueryString qs = new global::Microsoft.AspNetCore.Http.QueryString("?page=1");
        global::System.Console.WriteLine($"query={(object?)qs.Value ?? "Void"}");
        global::System.Console.WriteLine($"hasValue={qs.HasValue}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
