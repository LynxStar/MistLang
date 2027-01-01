#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        string DescribeVoid(System.ValueTuple v)
        {
            return "received void";
        }
        string desc = DescribeVoid(default(System.ValueTuple));
        Console.WriteLine(("DescribeVoid: " + desc));
        return 0;
    }
}
