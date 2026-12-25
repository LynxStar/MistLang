using Standard;

static string DescribeVoid(Void v)
{
    return "received void";
}
string desc = DescribeVoid(Void.Instance);
System.Console.WriteLine($"DescribeVoid: {desc}");
