using Standard;

namespace Snippet;

public class FixedBuffer<TSize>
    where TSize : IConstIntegral
{
    public static int Size => ((int)TSize.Value);

    public int GetSize()
    {
        return ((int)TSize.Value);
    }

    public string Describe()
    {
        return System.FormattableString.Invariant($"FixedBuffer<{((int)TSize.Value)}>");
    }

    public FixedBuffer()
    {
    }

    public static FixedBuffer<TSize> __CreateDefault()
    {
        return new FixedBuffer<TSize>();
    }
}

internal class BufferExample
{
    public static int Size()
    {
        return new FixedBuffer<Const_5>().GetSize();
    }

    public BufferExample()
    {
    }

    public static BufferExample __CreateDefault()
    {
        return new BufferExample();
    }
}
