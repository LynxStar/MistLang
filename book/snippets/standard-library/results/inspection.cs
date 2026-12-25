using Standard;

namespace ResultInspectionExample;

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public readonly struct ParseError : IError
{
    public ParseError(string message, int line)
    {
        this.Message = "";
        this.Line = default(int);
        Message = message;
        Line = line;
    }

    private ParseError(string p0, int p1, Mist.Emission.CSharp.__StructInit marker)
    {
        this.Message = p0;
        this.Line = p1;
    }

    internal static ParseError __FromParts(string p0, int p1, Mist.Emission.CSharp.__StructInit marker)
    {
        return new ParseError(p0, p1, default(Mist.Emission.CSharp.__StructInit));
    }

    public string Message { get; }

    public int Line { get; }
}

public class Program
{
    public static ResultʹOwnedʹUnrestricted__Standard_String__ResultInspectionExample_ParseError ReadTitle(string line)
    {
        if (line == "")
        {
            return ResultʹOwnedʹUnrestricted__Standard_String__ResultInspectionExample_ParseError.Failure(new ParseError("missing title", 1));
        }
        return ResultʹOwnedʹUnrestricted__Standard_String__ResultInspectionExample_ParseError.Success(line);
    }

    public static ResultʹOwnedʹUnrestricted__Standard_String__Standard_String Label(string line)
    {
        return ReadTitle(line).Value switch { { AsStringOrNull: string title } => ResultʹOwnedʹUnrestricted__Standard_String__Standard_String.Success($"Title: {title}"), { AsParseErrorOrNull: ParseError error } => ResultʹOwnedʹUnrestricted__Standard_String__Standard_String.Failure(System.FormattableString.Invariant($"line {error.Line}: {error.Message}")) };
    }

    public static void Show(ResultʹOwnedʹUnrestricted__Standard_String__Standard_String label)
    {
        {
            if (label.Value is string text)
            {
                if (label.IsSuccess)
                {
                    System.Console.WriteLine(text);
                }
                else
                {
                    System.Console.WriteLine($"failed at {text}");
                }
            }
        }
    }

    public static void Main()
    {
        Show(Label("Mist"));
        Show(Label(""));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
