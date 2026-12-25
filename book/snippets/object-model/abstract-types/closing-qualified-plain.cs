using Standard;

namespace Snippet;

public interface INamed<T>
{
    string Name();
}

public class Mixed : INamed<int>, INamed<string>
{
    public string Nameǀǀ0()
    {
        return "plain";
    }

    public string __Name_Mixed0()
    {
        return "qualified for int";
    }

    string INamed<int>.Name() => this.__Name_Mixed0();

    public Mixed()
    {
    }

    public static Mixed __CreateDefault()
    {
        return new Mixed();
    }

    string INamed<string>.Name() => this.Nameǀǀ0();
}

public class Program
{
    public static void Main(string[] args)
    {
        Mixed mixed = new Mixed();
        INamed<int> ints = mixed;
        INamed<string> strings = mixed;
        System.Console.WriteLine($"{mixed.Nameǀǀ0()}, {ints.Name()}, {strings.Name()}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
