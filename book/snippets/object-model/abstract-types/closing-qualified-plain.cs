using Standard;

namespace Snippet;

public interface INamed<T>
{
    string Name();
}

public class Mixed : Snippet.INamed<int>, Snippet.INamed<string>
{
    public string Name()
    {
        return "plain";
    }

    public string __Name_Mixed0()
    {
        return "qualified for int";
    }

    string Snippet.INamed<int>.Name() => this.__Name_Mixed0();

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
        Snippet.Mixed mixed = new Snippet.Mixed();
        Snippet.INamed<int> ints = mixed;
        Snippet.INamed<string> strings = mixed;
        System.Console.WriteLine($"{mixed.Name()}, {ints.Name()}, {strings.Name()}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
