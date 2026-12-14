using global::Standard;

namespace Snippet;

public class TypedBuffer<T, TSize>
    where TSize : IConstIntegral
{
    [global::System.Diagnostics.CodeAnalysis.AllowNull]
    public T Value;
    public static int Size => ((int)TSize.Value);

    public TypedBuffer(T value)
    {
        this.Value = value;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"TypedBuffer<{((int)TSize.Value)}>(value={(global::MistInvariant.Text(this.Value))})");
    }
}
