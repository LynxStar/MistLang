using global::Standard;

static string DescribeVoid(global::Standard.Void v)
{
    return "received void";
}
string desc = DescribeVoid(global::Standard.Void.Instance);
global::System.Console.WriteLine($"DescribeVoid: {desc}");
