#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        Console.WriteLine(MistText.Format(((object)new Snippet.IntParam_Of_Runtime_Int32(3).GetValue())));
        Console.WriteLine(new Snippet.BoolParam_Of_Runtime_Boolean(true).Describe());
        Console.WriteLine(new Snippet.CharParam_Of_Runtime_Char('A').Describe());
        return 0;
    }
}

#nullable enable annotations
namespace Snippet;
public class IntParam_Of_Runtime_Int32
{
    internal int __value_Snippet_IntParam___V;
    public int GetValue()
    {
        return this.__value_Snippet_IntParam___V;
    }
    public IntParam_Of_Runtime_Int32(int V)
    {
        this.__value_Snippet_IntParam___V = V;
    }
}

#nullable enable annotations
namespace Snippet;
public class BoolParam_Of_Runtime_Boolean
{
    internal bool __value_Snippet_BoolParam___V;
    public string Describe()
    {
        return (("BoolParam<" + MistText.Format(this.__value_Snippet_BoolParam___V)) + ">");
    }
    public BoolParam_Of_Runtime_Boolean(bool V)
    {
        this.__value_Snippet_BoolParam___V = V;
    }
}

#nullable enable annotations
namespace Snippet;
public class CharParam_Of_Runtime_Char
{
    internal char __value_Snippet_CharParam___V;
    public string Describe()
    {
        return (("CharParam<" + MistText.Format(this.__value_Snippet_CharParam___V)) + ">");
    }
    public CharParam_Of_Runtime_Char(char V)
    {
        this.__value_Snippet_CharParam___V = V;
    }
}
