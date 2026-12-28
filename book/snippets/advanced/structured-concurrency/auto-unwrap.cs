#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        async System.Threading.Tasks.Task<int> FetchData()
        {
            return 100;
        }
        async System.Threading.Tasks.Task<string> FormatData(int value)
        {
            return ("Value: " + MistText.Format(((object)value)));
        }
        async System.Threading.Tasks.Task Main()
        {
            int t5 = await FetchData();
            int result = t5;
            string t8 = await FormatData(result);
            string formatted = t8;
            Console.WriteLine(formatted);
        }
        return 0;
    }
}
