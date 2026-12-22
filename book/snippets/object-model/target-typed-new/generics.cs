using Standard;

namespace Snippet;

internal class Pair<T>
{
    [System.Diagnostics.CodeAnalysis.AllowNull]
    public T First;
    [System.Diagnostics.CodeAnalysis.AllowNull]
    public T Second;

    public Pair(T first, T second)
    {
        MistǀReceiver<T>.Rebind(ref this.First, first);
        MistǀReceiver<T>.Rebind(ref this.Second, second);
    }

    public string Describe()
    {
        return $"Pair({MistInvariant.Text(this.First)}, {MistInvariant.Text(this.Second)})";
    }
}

internal class Program
{
    public static void Main(string[] args)
    {
        Pair<int> intPair = new Pair<int>(1, 2);
        Pair<string> strPair = new Pair<string>("hello", "world");
        System.Console.WriteLine(intPair.Describe());
        System.Console.WriteLine(strPair.Describe());
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
