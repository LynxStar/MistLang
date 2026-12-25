using Standard;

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
        return System.FormattableString.Invariant($"Label({this.text}, {this.code})");
    }
}

public readonly struct Severity : System.IEquatable<Severity>
{
    private byte numberλ { get; init; }

    public static readonly Severity Critical = new Severity { numberλ = 0 };
    public static readonly Severity Warning = new Severity { numberλ = 1 };
    public static readonly Severity Info = new Severity { numberλ = 2 };

    private static readonly System.Runtime.CompilerServices.StrongBox<Label>? CriticalλHeld = new System.Runtime.CompilerServices.StrongBox<Label>(new Label("CRITICAL", 1));
    private static readonly System.Runtime.CompilerServices.StrongBox<Label>? WarningλHeld = new System.Runtime.CompilerServices.StrongBox<Label>(new Label("WARNING", 2));
    private static readonly System.Runtime.CompilerServices.StrongBox<Label>? InfoλHeld = new System.Runtime.CompilerServices.StrongBox<Label>(new Label("INFO", 3));

    public Label Value => numberλ switch
    {
        1 => Snippet.Severity.WarningλHeld!.Value,
        2 => Snippet.Severity.InfoλHeld!.Value,
        _ => Snippet.Severity.CriticalλHeld!.Value,
    };

    public static implicit operator Label(Severity e) => e.Value;

    public static explicit operator Severity?(Label value)
    {
        if(Equals(value, Snippet.Severity.CriticalλHeld!.Value)) return Snippet.Severity.Critical;
        if(Equals(value, Snippet.Severity.WarningλHeld!.Value)) return Snippet.Severity.Warning;
        if(Equals(value, Snippet.Severity.InfoλHeld!.Value)) return Snippet.Severity.Info;
        return null;
    }

    [System.Text.Json.Serialization.JsonConstructor]
    public Severity(Label value)
    {
        if ((Severity?)value is { } equal) { this = equal; return; }
        var text = System.Text.Json.JsonSerializer.Serialize<Label>(value);
        if (System.Text.Json.JsonSerializer.Serialize<Label>(Snippet.Severity.Critical.Value) == text) { this = Snippet.Severity.Critical; return; }
        if (System.Text.Json.JsonSerializer.Serialize<Label>(Snippet.Severity.Warning.Value) == text) { this = Snippet.Severity.Warning; return; }
        if (System.Text.Json.JsonSerializer.Serialize<Label>(Snippet.Severity.Info.Value) == text) { this = Snippet.Severity.Info; return; }
        throw new System.Text.Json.JsonException("The value is no variant of the enum 'Severity'.");
    }

    public bool Equals(Severity other) => numberλ == other.numberλ || System.Collections.Generic.EqualityComparer<Label>.Default.Equals(Value, other.Value);

    public override bool Equals(object? other) => other is Severity variant && Equals(variant);

    public override int GetHashCode() => Value is { } value ? System.Collections.Generic.EqualityComparer<Label>.Default.GetHashCode(value) : 0;

    public static bool operator ==(Severity left, Severity right) => left.Equals(right);

    public static bool operator !=(Severity left, Severity right) => !left.Equals(right);

    public override string ToString() => numberλ switch
    {
        1 => "Warning",
        2 => "Info",
        _ => "Critical",
    };
}
