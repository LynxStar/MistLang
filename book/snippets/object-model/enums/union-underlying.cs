using Standard;

namespace Snippet;

public readonly struct MixedResult : System.IEquatable<MixedResult>
{
    private byte numberλ { get; init; }

    public static readonly MixedResult Success = new MixedResult { numberλ = 0 };
    public static readonly MixedResult ErrorMsg = new MixedResult { numberλ = 1 };

    private static readonly Union_Int32_String SuccessλHeld = 0;
    private static readonly Union_Int32_String ErrorMsgλHeld = "error";

    public Union_Int32_String Value => numberλ switch
    {
        1 => Snippet.MixedResult.ErrorMsgλHeld,
        _ => Snippet.MixedResult.SuccessλHeld,
    };

    public static implicit operator Union_Int32_String(MixedResult e) => e.Value;

    public static explicit operator MixedResult?(Union_Int32_String value)
    {
        if(Equals(value, Snippet.MixedResult.SuccessλHeld)) return Snippet.MixedResult.Success;
        if(Equals(value, Snippet.MixedResult.ErrorMsgλHeld)) return Snippet.MixedResult.ErrorMsg;
        return null;
    }

    [System.Text.Json.Serialization.JsonConstructor]
    public MixedResult(Union_Int32_String value) => this = (MixedResult?)value ?? throw new System.Text.Json.JsonException("The value is no variant of the enum 'MixedResult'.");

    public bool Equals(MixedResult other) => numberλ == other.numberλ;

    public override bool Equals(object? other) => other is MixedResult variant && Equals(variant);

    public override int GetHashCode() => numberλ.GetHashCode();

    public static bool operator ==(MixedResult left, MixedResult right) => left.Equals(right);

    public static bool operator !=(MixedResult left, MixedResult right) => !left.Equals(right);

    public override string ToString() => numberλ switch
    {
        1 => "ErrorMsg",
        _ => "Success",
    };
}
