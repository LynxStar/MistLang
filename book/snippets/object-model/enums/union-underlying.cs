using global::Standard;

namespace Snippet;

public sealed record class MixedResult(Union_Int32_String Value)
{
    public static readonly MixedResult Success = new MixedResult(0);
    public static readonly MixedResult ErrorMsg = new MixedResult("error");

    public static implicit operator Union_Int32_String(MixedResult e) => e.Value;

    public static explicit operator MixedResult?(Union_Int32_String value)
    {
        if(Equals(value, global::Snippet.MixedResult.Success.Value)) return global::Snippet.MixedResult.Success;
        if(Equals(value, global::Snippet.MixedResult.ErrorMsg.Value)) return global::Snippet.MixedResult.ErrorMsg;
        return null;
    }

    public override string ToString()
    {
        if(ReferenceEquals(this, global::Snippet.MixedResult.Success)) return "Success";
        if(ReferenceEquals(this, global::Snippet.MixedResult.ErrorMsg)) return "ErrorMsg";
        return Value.ToString()!;
    }
}
