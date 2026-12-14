using global::Standard;

namespace Snippet;

public class TypeIdentity
{
    public static string AcceptFive(global::Snippet.FixedBuffer<Const_5> buf)
    {
        return global::System.FormattableString.Invariant($"Accepted FixedBuffer<{buf.GetSize()}>");
    }

    public TypeIdentity()
    {
    }

    public static TypeIdentity __CreateDefault()
    {
        return new TypeIdentity();
    }
}
