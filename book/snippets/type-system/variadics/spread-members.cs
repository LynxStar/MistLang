#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] cmdArgs)
    {
        Bundle_Of_Pack_Of_Int32_And_String_And_Boolean bundle = new Bundle_Of_Pack_Of_Int32_And_String_And_Boolean(new System.ValueTuple<int, string, bool>(42, "hi", true));
        string t3 = MistText.Format(bundle.Item.Item1);
        string t4 = bundle.Item.Item2;
        string t6 = MistText.Format(bundle.Item.Item3);
        Console.WriteLine(((((("agg=" + t3) + ":") + t4) + ":") + t6));
        Console.WriteLine(("item1=" + MistText.Format(bundle.Item.Item1)));
        System.Func<int, string, bool, string> fmt = (int a, string b, bool c) =>
        {
            string t15 = MistText.Format(a);
            string t16 = b;
            string t17 = MistText.Format(c);
            return ((((t15 + "-") + t16) + "-") + t17);
        };
        string mapped = bundle.Map(fmt);
        Console.WriteLine(("map=" + mapped));
    }
}

#nullable enable annotations
namespace Snippet;
public class Bundle_Of_Pack_Of_Int32_And_String_And_Boolean
{
    public System.ValueTuple<int, string, bool> Item;
    public Bundle_Of_Pack_Of_Int32_And_String_And_Boolean(System.ValueTuple<int, string, bool> values)
    {
        this.Item = values;
    }
    public string Map(System.Func<int, string, bool, string> f)
    {
        System.Func<int, string, bool, string> t1 = f;
        System.ValueTuple<int, string, bool> t2 = this.Item;
        return t1(t2.Item1, t2.Item2, t2.Item3);
    }
}
