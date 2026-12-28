#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        Union_String_String ReadSeat(object input)
        {
            string seat = default(string);
            object t1 = input;
            Union_String_String t2;
            bool t4;
            if ((((object)t1) is string))
            {
                string t5 = ((string)((object)t1));
                bool t7;
                if (MistRegexPatterns.Match_pattern0(t5))
                {
                    seat = t5;
                    t7 = true;
                }
                else
                {
                    t7 = false;
                }
                t4 = t7;
            }
            else
            {
                t4 = false;
            }
            if (t4)
            {
                t2 = new Union_String_String("Standard.String", ((object)seat));
            }
            else
            {
                t2 = new Union_String_String("Standard.String", ((object)"Expected a seat such as A7"));
            }
            return t2;
        }
        Snippet.Record_Of_Pack_Of_String_And_Int32 selected = new Snippet.Record_Of_Pack_Of_String_And_Int32(new System.ValueTuple<string, int>("A", 7));
        Snippet.Record_Of_Pack_Of_String_And_Int32 t11 = selected;
        System.Func<string, int, string> t15 = (string row, int number) =>
        {
            return (row + MistText.Format(number));
        };
        string selectedLabel = t11.Map(t15);
        object t16 = ((object)selectedLabel);
        Union_String_String t17 = ReadSeat(t16);
        Console.WriteLine(MistText.Format(t17.Payload));
        Snippet.Record_Of_Pack_Of_String_And_Int32_And_Int32 adjacent = new Snippet.Record_Of_Pack_Of_String_And_Int32_And_Int32(new System.ValueTuple<string, int, int>("A", 7, 1));
        Snippet.Record_Of_Pack_Of_String_And_Int32_And_Int32 t20 = adjacent;
        System.Func<string, int, int, string> t27 = (string row, int number, int offset) =>
        {
            return (row + MistText.Format((number + offset)));
        };
        string adjacentLabel = t20.Map(t27);
        object t28 = ((object)adjacentLabel);
        Union_String_String t29 = ReadSeat(t28);
        Console.WriteLine(MistText.Format(t29.Payload));
        object t31 = ((object)"AC");
        Union_String_String t32 = ReadSeat(t31);
        Console.WriteLine(MistText.Format(t32.Payload));
        object t34 = ((object)7);
        Union_String_String t35 = ReadSeat(t34);
        Console.WriteLine(MistText.Format(t35.Payload));
        return 0;
    }
}

#nullable enable annotations
namespace Snippet;
internal class Record_Of_Pack_Of_String_And_Int32
{
    internal System.ValueTuple<string, int> __storage_Fields;
    public Record_Of_Pack_Of_String_And_Int32(System.ValueTuple<string, int> values)
    {
        this.__storage_Fields = values;
    }
    public string Map(System.Func<string, int, string> project)
    {
        System.Func<string, int, string> t1 = project;
        System.ValueTuple<string, int> t2 = this.__storage_Fields;
        return t1(t2.Item1, t2.Item2);
    }
    private System.ValueTuple<string, int> Fields
    {
        get
        {
            return this.__storage_Fields;
        }
    }
}

#nullable enable annotations
namespace Snippet;
internal class Record_Of_Pack_Of_String_And_Int32_And_Int32
{
    internal System.ValueTuple<string, int, int> __storage_Fields;
    public Record_Of_Pack_Of_String_And_Int32_And_Int32(System.ValueTuple<string, int, int> values)
    {
        this.__storage_Fields = values;
    }
    public string Map(System.Func<string, int, int, string> project)
    {
        System.Func<string, int, int, string> t1 = project;
        System.ValueTuple<string, int, int> t2 = this.__storage_Fields;
        return t1(t2.Item1, t2.Item2, t2.Item3);
    }
    private System.ValueTuple<string, int, int> Fields
    {
        get
        {
            return this.__storage_Fields;
        }
    }
}
