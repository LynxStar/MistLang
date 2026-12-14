using global::Standard;

async global::System.Threading.Tasks.Task<int> FetchData()
{
    return 100;
}
async global::System.Threading.Tasks.Task<string> FormatData(int value)
{
    return "Value: " + value.ToString(global::System.Globalization.CultureInfo.InvariantCulture);
}
async global::System.Threading.Tasks.Task Main()
{
    int result = await FetchData();
    string formatted = await FormatData(result);
    global::System.Console.WriteLine(formatted);
}
