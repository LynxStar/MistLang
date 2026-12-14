using global::Standard;

namespace Snippet;

public class Label
{
    public readonly string text;
    public readonly int code;

    public Label(string text, int code)
    {
        this.text = "";
        this.code = default(int);
        this.text = text;
        this.code = code;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Label({this.text}, {this.code})");
    }
}

public sealed record class Severity(global::Snippet.Label Value)
{
    public static readonly Severity Critical = new Severity(new global::Snippet.Label("CRITICAL", 1));
    public static readonly Severity Warning = new Severity(new global::Snippet.Label("WARNING", 2));
    public static readonly Severity Info = new Severity(new global::Snippet.Label("INFO", 3));

    public static implicit operator global::Snippet.Label(Severity e) => e.Value;

    public static explicit operator Severity?(global::Snippet.Label value)
    {
        if(Equals(value, global::Snippet.Severity.Critical.Value)) return global::Snippet.Severity.Critical;
        if(Equals(value, global::Snippet.Severity.Warning.Value)) return global::Snippet.Severity.Warning;
        if(Equals(value, global::Snippet.Severity.Info.Value)) return global::Snippet.Severity.Info;
        return null;
    }

    public override string ToString()
    {
        if(ReferenceEquals(this, global::Snippet.Severity.Critical)) return "Critical";
        if(ReferenceEquals(this, global::Snippet.Severity.Warning)) return "Warning";
        if(ReferenceEquals(this, global::Snippet.Severity.Info)) return "Info";
        return Value.ToString()!;
    }
}
