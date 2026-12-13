using global::Standard;

namespace Snippet;

public class Program
{
    public static int Negate(int x)
    {
        return -x;
    }

    public static async global::System.Threading.Tasks.Task<int> Fetch()
    {
        return 7;
    }

    public static async global::System.Threading.Tasks.Task<int> Read()
    {
        return await Fetch();
    }

    public static void Main(string[] args)
    {
        global::System.Func<int, int> fn = Negate;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"fn(42)={fn(42)}"));
        global::System.Func<int> read = ((global::System.Func<int>)(() => global::Snippet.Program.Read().GetAwaiter().GetResult()));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"read()={read()}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
