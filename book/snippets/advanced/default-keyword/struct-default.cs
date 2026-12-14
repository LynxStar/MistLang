using global::Standard;

namespace Snippet;

[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
public readonly struct Container
{
    public readonly int Code;
    public readonly string Label;

    public Container()
    {
        this.Code = default(int);
        this.Label = "";
        this.Code = 99;
        this.Label = "constructed";
    }

    private Container(int p0, string p1, global::Mist.Emission.CSharp.__StructInit marker)
    {
        this.Code = p0;
        this.Label = p1;
    }

    internal static Container __FromParts(int p0, string p1, global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new Container(p0, p1, default(global::Mist.Emission.CSharp.__StructInit));
    }

    private Container(global::Mist.Emission.CSharp.__DefaultInit marker)
    {
        this.Code = 42;
        this.Label = "defaulted";
    }

    public static Container __CreateDefault()
    {
        return new Container(default(global::Mist.Emission.CSharp.__DefaultInit));
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Container c1 = new global::Snippet.Container();
        global::Snippet.Container c2 = global::Snippet.Container.__CreateDefault();
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"new Container() = Code={c1.Code}, Label={c1.Label}"));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"default(Container) = Code={c2.Code}, Label={c2.Label}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
