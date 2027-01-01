#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static int Negate(int x)
    {
        return (-x);
    }
    public static async System.Threading.Tasks.Task<int> Fetch()
    {
        return 7;
    }
    public static async System.Threading.Tasks.Task<int> Read()
    {
        int t2 = await Program.Fetch();
        return t2;
    }
    public static async System.Threading.Tasks.Task Main(string[] args)
    {
        System.Func<int, int> fn = (int x) =>
        {
            return Program.Negate(x);
        };
        Console.WriteLine(("fn(42)=" + MistText.Format(fn(42))));
        System.Func<System.Threading.Tasks.Task<int>> read = async () =>
        {
            int t6 = await Program.Read();
            return t6;
        };
        int t8 = await read();
        Console.WriteLine(("read()=" + MistText.Format(t8)));
    }
}
