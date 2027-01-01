#nullable enable annotations
using HashCode = System.HashCode;
namespace Snippet;
public readonly struct MixedResult
{
    internal readonly byte __position;
    public static readonly MixedResult Success = new MixedResult(0, true);
    public static readonly MixedResult ErrorMsg = new MixedResult(1, true);
    private static readonly Union_Int32_String __payload0 = Snippet.MixedResult.Initialize_Success();
    private static readonly Union_Int32_String __payload1 = Snippet.MixedResult.Initialize_ErrorMsg();
    internal static Union_Int32_String Initialize_Success()
    {
        return new Union_Int32_String("Standard.Int32", ((object)0));
    }
    internal static Union_Int32_String Initialize_ErrorMsg()
    {
        return new Union_Int32_String("Standard.String", ((object)"error"));
    }
    private MixedResult(byte tag, bool __1)
    {
        this.__position = tag;
    }
    public Union_Int32_String Value
    {
        get
        {
            if ((this.__position == 0))
            {
                return Snippet.MixedResult.__payload0;
            }
            if ((this.__position == 1))
            {
                return Snippet.MixedResult.__payload1;
            }
            throw new System.InvalidOperationException();
        }
    }
    public override string ToString()
    {
        if ((this.__position == 0))
        {
            return "Success";
        }
        if ((this.__position == 1))
        {
            return "ErrorMsg";
        }
        throw new System.InvalidOperationException();
    }
    public override bool Equals(object other)
    {
        return ((other is MixedResult) && ((this.__position == ((MixedResult)other).__position) || object.Equals(this.Value, ((MixedResult)other).Value)));
    }
    public override int GetHashCode()
    {
        return HashCode.Combine(this.Value);
    }
    public static implicit operator Union_Int32_String(MixedResult member)
    {
        return member.Value;
    }
    [System.Text.Json.Serialization.JsonConstructor]
    public MixedResult(Union_Int32_String value)
    {
        if (object.Equals(value, Snippet.MixedResult.__payload0))
        {
            this = Snippet.MixedResult.Success;
            return;
        }
        if (object.Equals(value, Snippet.MixedResult.__payload1))
        {
            this = Snippet.MixedResult.ErrorMsg;
            return;
        }
        if (object.Equals(System.Text.Json.JsonSerializer.Serialize(value), System.Text.Json.JsonSerializer.Serialize(Snippet.MixedResult.__payload0)))
        {
            this = Snippet.MixedResult.Success;
            return;
        }
        if (object.Equals(System.Text.Json.JsonSerializer.Serialize(value), System.Text.Json.JsonSerializer.Serialize(Snippet.MixedResult.__payload1)))
        {
            this = Snippet.MixedResult.ErrorMsg;
            return;
        }
        throw new System.Text.Json.JsonException();
    }
}
