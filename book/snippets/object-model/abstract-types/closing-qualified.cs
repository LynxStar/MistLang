using global::Standard;

namespace Snippet;

public interface INamed<T>
{
    string Name();
}

public interface ISized<TN>
    where TN : IConstIntegral
{
    public static int N => ((int)TN.Value);

    int Size();
}

public class Both : global::Snippet.INamed<int>, global::Snippet.INamed<string>, global::Snippet.ISized<Const_1>, global::Snippet.ISized<Const_2>
{
    public string __Name_Both0()
    {
        return "for int";
    }

    string global::Snippet.INamed<int>.Name() => this.__Name_Both0();

    public string __Name_Both1()
    {
        return "for string";
    }

    string global::Snippet.INamed<string>.Name() => this.__Name_Both1();

    public int __Size_Both2()
    {
        return 17;
    }

    int global::Snippet.ISized<Const_1>.Size() => this.__Size_Both2();

    public int __Size_Both3()
    {
        return 5000;
    }

    int global::Snippet.ISized<Const_2>.Size() => this.__Size_Both3();

    public Both()
    {
    }

    public static Both __CreateDefault()
    {
        return new Both();
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Both both = new global::Snippet.Both();
        global::Snippet.INamed<int> ints = both;
        global::Snippet.INamed<string> strings = both;
        global::Snippet.ISized<Const_1> one = both;
        global::Snippet.ISized<Const_2> two = both;
        global::System.Console.WriteLine($"{ints.Name()}, {strings.Name()}");
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"{one.Size()}, {two.Size()}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
