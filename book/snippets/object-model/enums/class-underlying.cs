#nullable enable annotations
namespace Snippet;
public class Label
{
    public readonly string text;
    public readonly int code;
    public Label(string text, int code)
    {
        this.text = text;
        this.code = code;
    }
    public string Describe()
    {
        string t1 = this.text;
        string t3 = MistText.Format(this.code);
        return (((("Label(" + t1) + ", ") + t3) + ")");
    }
}

#nullable enable annotations
using HashCode = System.HashCode;
namespace Snippet;
public readonly struct Severity
{
    internal readonly byte __position;
    public static readonly Severity Critical = new Severity(0, true);
    public static readonly Severity Warning = new Severity(1, true);
    public static readonly Severity Info = new Severity(2, true);
    private static readonly Label __payload0 = Snippet.Severity.Initialize_Critical();
    private static readonly Label __payload1 = Snippet.Severity.Initialize_Warning();
    private static readonly Label __payload2 = Snippet.Severity.Initialize_Info();
    internal static Label Initialize_Critical()
    {
        return new Label("CRITICAL", 1);
    }
    internal static Label Initialize_Warning()
    {
        return new Label("WARNING", 2);
    }
    internal static Label Initialize_Info()
    {
        return new Label("INFO", 3);
    }
    private Severity(byte tag, bool __1)
    {
        this.__position = tag;
    }
    public Label Value
    {
        get
        {
            if ((this.__position == 0))
            {
                return Snippet.Severity.__payload0;
            }
            if ((this.__position == 1))
            {
                return Snippet.Severity.__payload1;
            }
            if ((this.__position == 2))
            {
                return Snippet.Severity.__payload2;
            }
            throw new System.InvalidOperationException();
        }
    }
    public override string ToString()
    {
        if ((this.__position == 0))
        {
            return "Critical";
        }
        if ((this.__position == 1))
        {
            return "Warning";
        }
        if ((this.__position == 2))
        {
            return "Info";
        }
        throw new System.InvalidOperationException();
    }
    public override bool Equals(object other)
    {
        return ((other is Severity) && ((this.__position == ((Severity)other).__position) || object.Equals(this.Value, ((Severity)other).Value)));
    }
    public override int GetHashCode()
    {
        return HashCode.Combine(this.Value);
    }
    public static implicit operator Label(Severity member)
    {
        return member.Value;
    }
    [System.Text.Json.Serialization.JsonConstructor]
    public Severity(Label value)
    {
        if (object.Equals(value, Snippet.Severity.__payload0))
        {
            this = Snippet.Severity.Critical;
            return;
        }
        if (object.Equals(value, Snippet.Severity.__payload1))
        {
            this = Snippet.Severity.Warning;
            return;
        }
        if (object.Equals(value, Snippet.Severity.__payload2))
        {
            this = Snippet.Severity.Info;
            return;
        }
        if (object.Equals(System.Text.Json.JsonSerializer.Serialize(value), System.Text.Json.JsonSerializer.Serialize(Snippet.Severity.__payload0)))
        {
            this = Snippet.Severity.Critical;
            return;
        }
        if (object.Equals(System.Text.Json.JsonSerializer.Serialize(value), System.Text.Json.JsonSerializer.Serialize(Snippet.Severity.__payload1)))
        {
            this = Snippet.Severity.Warning;
            return;
        }
        if (object.Equals(System.Text.Json.JsonSerializer.Serialize(value), System.Text.Json.JsonSerializer.Serialize(Snippet.Severity.__payload2)))
        {
            this = Snippet.Severity.Info;
            return;
        }
        throw new System.Text.Json.JsonException();
    }
}
