#nullable enable annotations
using Console = System.Console;
namespace Variadic;
public class Program
{
    public static void Main()
    {
        Row_Of_Pack_Of_String_And_Int32 seat = new Row_Of_Pack_Of_String_And_Int32(new System.ValueTuple<string, int>("A", 7));
        Row_Of_Pack_Of_String_And_Int32 t2 = seat;
        System.Func<string, int, string> t6 = (string r, int n) =>
        {
            return (r + MistText.Format(n));
        };
        string code = t2.Map(t6);
        Row_Of_Pack_Of_Int32_And_Int32_And_Int32 rgb = new Row_Of_Pack_Of_Int32_And_Int32_And_Int32(new System.ValueTuple<int, int, int>(2, 3, 4));
        Row_Of_Pack_Of_Int32_And_Int32_And_Int32 t8 = rgb;
        System.Func<int, int, int, int> t14 = (int r, int g, int b) =>
        {
            return ((r + g) + b);
        };
        int sum = t8.Map(t14);
        Console.WriteLine(code);
        Console.WriteLine(MistText.Format(((object)sum)));
    }
}

#nullable enable annotations
namespace Variadic;
public class Row_Of_Pack_Of_String_And_Int32
{
    internal System.ValueTuple<string, int> __storage_fields;
    public Row_Of_Pack_Of_String_And_Int32(System.ValueTuple<string, int> values)
    {
        this.__storage_fields = values;
    }
    public string Map(System.Func<string, int, string> f)
    {
        System.Func<string, int, string> t1 = f;
        System.ValueTuple<string, int> t2 = this.__storage_fields;
        return t1(t2.Item1, t2.Item2);
    }
    private System.ValueTuple<string, int> fields
    {
        get
        {
            return this.__storage_fields;
        }
    }
}

#nullable enable annotations
namespace Variadic;
public class Row_Of_Pack_Of_Int32_And_Int32_And_Int32
{
    internal System.ValueTuple<int, int, int> __storage_fields;
    public Row_Of_Pack_Of_Int32_And_Int32_And_Int32(System.ValueTuple<int, int, int> values)
    {
        this.__storage_fields = values;
    }
    public int Map(System.Func<int, int, int, int> f)
    {
        System.Func<int, int, int, int> t1 = f;
        System.ValueTuple<int, int, int> t2 = this.__storage_fields;
        return t1(t2.Item1, t2.Item2, t2.Item3);
    }
    private System.ValueTuple<int, int, int> fields
    {
        get
        {
            return this.__storage_fields;
        }
    }
}
