#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static async System.Threading.Tasks.Task<string> FetchData(int id)
    {
        return ("data-" + MistText.Format(id));
    }
    public static async System.Threading.Tasks.Task Main(string[] args)
    {
        System.Func<int, System.Threading.Tasks.Task<string>> fetcher = async (int id) =>
        {
            string t3 = await Program.FetchData(id);
            return t3;
        };
        string t6 = await fetcher(1);
        Console.WriteLine(("fetcher(1)=" + t6));
        System.Func<int, System.Threading.Tasks.Task<string>> syncFetcher = async (int id) =>
        {
            string t10 = await Program.FetchData(id);
            return t10;
        };
        string t12 = await syncFetcher(2);
        Console.WriteLine(("syncFetcher(2)=" + t12));
    }
}
