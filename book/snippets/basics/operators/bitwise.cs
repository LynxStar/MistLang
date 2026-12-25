using Standard;

namespace OperatorExample;

public readonly struct Mode : System.IEquatable<Mode>
{
    private byte numberλ { get; init; }

    public static readonly Mode Execute = new Mode { numberλ = 0 };

    private static readonly int ExecuteλHeld = unchecked((int)(((int)(1)) << ((int)(3))));

    public int Value => numberλ switch
    {
        _ => OperatorExample.Mode.ExecuteλHeld,
    };

    public static implicit operator int(Mode e) => e.Value;

    public static explicit operator Mode?(int value)
    {
        if(Equals(value, OperatorExample.Mode.ExecuteλHeld)) return OperatorExample.Mode.Execute;
        return null;
    }

    public Mode(int value) : this(value, null) { }

    [System.Text.Json.Serialization.JsonConstructor]
    private Mode(int value, string? Writtenλ) => this = Readλ(value, Writtenλ) ?? throw new System.Text.Json.JsonException("The value is no variant of the enum 'Mode'.");

    [System.Text.Json.Serialization.JsonInclude]
    [System.Text.Json.Serialization.JsonPropertyName("Member")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    private string? Writtenλ => Readλ(Value, null)?.numberλ == numberλ ? null : ToString();

    private static Mode? Readλ(int value, string? member)
    {
        if(member is null && (Mode?)value is { } equal) return equal;
        var read = value;
        Mode? found = null;
        if((member is null || member == "Execute") && Equals(OperatorExample.Mode.Execute.Value, read)) { if(found is not null) return null; found = OperatorExample.Mode.Execute; }
        return found;
    }

    public bool Equals(Mode other) => numberλ == other.numberλ || System.Collections.Generic.EqualityComparer<int>.Default.Equals(Value, other.Value);

    public override bool Equals(object? other) => other is Mode variant && Equals(variant);

    public override int GetHashCode() => Value is { } value ? System.Collections.Generic.EqualityComparer<int>.Default.GetHashCode(value) : 0;

    public static bool operator ==(Mode left, Mode right) => left.Equals(right);

    public static bool operator !=(Mode left, Mode right) => !left.Equals(right);

    public override string ToString() => numberλ switch
    {
        _ => "Execute",
    };
}

public class Program
{
    private static int Low(int value)
    {
        return unchecked((int)(((int)(value)) & ((int)(7))));
    }

    private static int Pick(int bits, int n)
    {
        return unchecked((int)(((int)(bits)) >> ((int)(unchecked((int)(((int)(n)) & ((int)(31))))))));
    }

    public static void Main()
    {
        int flags = 5;
        byte b = 15;
        byte low = unchecked((byte)(((byte)(b)) & ((byte)(15))));
        b &= unchecked((byte)(~(4)));
        b |= 128;
        b ^= 1;
        b <<= ((int)(1));
        b >>= ((int)(2));
        System.Console.WriteLine(System.FormattableString.Invariant($"mask={low}, changed={b}"));
        System.Console.WriteLine(System.FormattableString.Invariant($"and={unchecked((int)(((int)(flags)) & ((int)(1))))}, or={unchecked((int)(((int)(flags)) | ((int)(2))))}, xor={unchecked((int)(((int)(flags)) ^ ((int)(3))))}, not={unchecked((int)(~(flags)))}"));
        System.Console.WriteLine(System.FormattableString.Invariant($"shift={unchecked((int)(((int)(1)) << ((int)(3))))}, bounded={Low(flags)}, picked={Pick(128, 35)}"));
        System.Console.WriteLine(System.FormattableString.Invariant($"comparison={(unchecked((int)(((int)(flags)) & ((int)(1))))) == 1}, enum={((int)(OperatorExample.Mode.Execute))}"));
        System.Console.WriteLine(flags is 5 and not 6);
        System.Console.WriteLine(flags switch { 5 => "five", var _ => "other" });
        bool truth = true;
        System.Console.WriteLine(truth switch { true when new bool?(true).GetValueOrDefault() => "yes", false when new bool?(true).GetValueOrDefault() => "no", var _ => "future" });
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
