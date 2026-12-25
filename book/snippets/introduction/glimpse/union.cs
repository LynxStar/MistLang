using Standard;

namespace Services;

public class Program
{
    public static string Describe(Union_Int32_String service)
    {
        return service switch { { AsInt32OrNull: int port } => System.FormattableString.Invariant($"Port {port}"), { AsStringOrNull: string name } => name };
    }

    public static void Main()
    {
        System.Console.WriteLine(Describe(443));
        System.Console.WriteLine(Describe("https"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
