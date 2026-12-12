using global::Standard;

namespace StampableInference;

[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Box<T>
{
    public T Item;

    public Box(T item)
    {
        this.Item = default(Box<T>).Item!;
        this.Item = item;
    }

    private Box(T p0, global::Mist.Emission.CSharp.__StructInit marker)
    {
        this.Item = p0;
    }

    internal static Box<T> __FromParts(T p0, global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new Box<T>(p0, default(global::Mist.Emission.CSharp.__StructInit));
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::StampableInference.Box<int>[] numbers = new global::StampableInference.Box<int>[2];
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"numbers[0].Item={numbers[0].Item}"));
        global::StampableInference.Box<string> text = new global::StampableInference.Box<string>("ready");
        global::System.Console.WriteLine($"text.Item={text.Item}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
