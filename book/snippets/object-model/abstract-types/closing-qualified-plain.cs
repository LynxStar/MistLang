using global::Standard;

namespace Snippet;

public interface INamed<T>
{
    string Name();
}

public class Mixed : global::Snippet.INamed<int>, global::Snippet.INamed<string>
{
    public string Name()
    {
        return "plain";
    }

    public string __Name_Mixed0()
    {
        return "qualified for int";
    }

    string global::Snippet.INamed<int>.Name() => this.__Name_Mixed0();

    public Mixed()
    {
    }

    public static Mixed __CreateDefault()
    {
        return new Mixed();
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Mixed mixed = new global::Snippet.Mixed();
        global::Snippet.INamed<int> ints = mixed;
        global::Snippet.INamed<string> strings = mixed;
        global::System.Console.WriteLine($"{mixed.Name()}, {ints.Name()}, {strings.Name()}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
