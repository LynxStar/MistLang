using global::Standard;

namespace Snippet;

public class FixedBuffer<TSize>
    where TSize : IConstIntegral
{
    public static int Size => ((int)TSize.Value);

    public FixedBuffer()
    {
    }

    public static FixedBuffer<TSize> __CreateDefault()
    {
        return new FixedBuffer<TSize>();
    }
}

public class SmallBuffer : global::Snippet.FixedBuffer<Const_10>
{
    public SmallBuffer()
    {
    }

    public new static SmallBuffer __CreateDefault()
    {
        return new SmallBuffer();
    }
}

public class Program
{
    public static void Main()
    {
        global::System.Console.WriteLine(global::Snippet.FixedBuffer<Const_5>.Size.ToString(global::System.Globalization.CultureInfo.InvariantCulture));
        global::System.Console.WriteLine(global::Snippet.FixedBuffer<Const_5>.Size.ToString(global::System.Globalization.CultureInfo.InvariantCulture));
        global::System.Console.WriteLine(global::Snippet.FixedBuffer<Const_10>.Size.ToString(global::System.Globalization.CultureInfo.InvariantCulture));
        global::System.Console.WriteLine(((int)6).ToString(global::System.Globalization.CultureInfo.InvariantCulture));
        global::System.Console.WriteLine(((int)7).ToString(global::System.Globalization.CultureInfo.InvariantCulture));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
