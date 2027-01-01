#nullable enable annotations
using Console = System.Console;
namespace ResultInspectionExample;
public class Program
{
    public static ResultʹOwnedʹUnrestricted_Of_String_And_ResultInspectionExample_ParseError ReadTitle(string line)
    {
        if ((line == ""))
        {
            return new ResultʹOwnedʹUnrestricted_Of_String_And_ResultInspectionExample_ParseError(false, "ResultInspectionExample.ParseError", ((object)new ParseError("missing title", 1)));
        }
        return new ResultʹOwnedʹUnrestricted_Of_String_And_ResultInspectionExample_ParseError(true, "Standard.String", ((object)line));
    }
    public static ResultʹOwnedʹUnrestricted_Of_String_And_String Label(string line)
    {
        string title = default(string);
        ParseError error = default(ParseError);
        ResultʹOwnedʹUnrestricted_Of_String_And_ResultInspectionExample_ParseError t2 = Program.ReadTitle(line);
        Union_ResultInspectionExample_ParseError_String t3 = new Union_ResultInspectionExample_ParseError_String(t2.Tag, t2.Payload);
        ResultʹOwnedʹUnrestricted_Of_String_And_String t4;
        bool t5 = (t3.Payload is string);
        if (t5)
        {
            title = ((string)t3.Payload);
            t4 = new ResultʹOwnedʹUnrestricted_Of_String_And_String(true, "Standard.String", ((object)("Title: " + title)));
        }
        else
        {
            bool t10 = (t3.Payload is ParseError);
            if (t10)
            {
                error = ((ParseError)t3.Payload);
                string t13 = MistText.Format(error.__storage_Line);
                string t14 = error.__storage_Message;
                t4 = new ResultʹOwnedʹUnrestricted_Of_String_And_String(false, "Standard.String", ((object)((("line " + t13) + ": ") + t14)));
            }
            else
            {
                throw new System.Diagnostics.UnreachableException();
            }
        }
        return t4;
    }
    public static void Show(ResultʹOwnedʹUnrestricted_Of_String_And_String label)
    {
        string text = default(string);
        text = ((string)label.Payload);
        if (true)
        {
            if (label.Success)
            {
                Console.WriteLine(text);
            }
            else
            {
                Console.WriteLine(("failed at " + text));
            }
        }
    }
    public static void Main()
    {
        Program.Show(Program.Label("Mist"));
        Program.Show(Program.Label(""));
    }
}

#nullable enable annotations
namespace ResultInspectionExample;
public readonly struct ParseError : Standard.IError
{
    internal readonly string __storage_Message;
    internal readonly int __storage_Line;
    public ParseError(string message, int line)
    {
        this.__storage_Message = message;
        this.__storage_Line = line;
    }
    public string Message
    {
        get
        {
            return this.__storage_Message;
        }
    }
    public int Line
    {
        get
        {
            return this.__storage_Line;
        }
    }
}
