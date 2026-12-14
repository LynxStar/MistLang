using global::Standard;

namespace Snippet;

public class Program
{
    public static async global::System.Threading.Tasks.Task<string> FetchData(int id)
    {
        return global::System.FormattableString.Invariant($"data-{id}");
    }

    public static async global::System.Threading.Tasks.Task Main(string[] args)
    {
        global::System.Func<int, global::System.Threading.Tasks.Task<string>> fetcher = async (int id) => await FetchData(id);
        global::System.Console.WriteLine($"fetcher(1)={await fetcher(1)}");
        global::System.Func<int, string> syncFetcher = (int id) => FetchData(id).GetAwaiter().GetResult();
        global::System.Console.WriteLine($"syncFetcher(2)={syncFetcher(2)}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
