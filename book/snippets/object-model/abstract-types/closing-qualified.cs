using Standard;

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

public class Both : Snippet.INamed<int>, Snippet.INamed<string>, Snippet.ISized<Const_1>, Snippet.ISized<Const_2>
{
    public string __Name_Both0()
    {
        return "for int";
    }

    string Snippet.INamed<int>.Name() => this.__Name_Both0();

    public string __Name_Both1()
    {
        return "for string";
    }

    string Snippet.INamed<string>.Name() => this.__Name_Both1();

    public int __Size_Both2()
    {
        return 17;
    }

    int Snippet.ISized<Const_1>.Size() => this.__Size_Both2();

    public int __Size_Both3()
    {
        return 5000;
    }

    int Snippet.ISized<Const_2>.Size() => this.__Size_Both3();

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
        Snippet.Both both = new Snippet.Both();
        Snippet.INamed<int> ints = both;
        Snippet.INamed<string> strings = both;
        Snippet.ISized<Const_1> one = both;
        Snippet.ISized<Const_2> two = both;
        System.Console.WriteLine($"{ints.Name()}, {strings.Name()}");
        System.Console.WriteLine(System.FormattableString.Invariant($"{one.Size()}, {two.Size()}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
