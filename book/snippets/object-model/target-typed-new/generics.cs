using global::Standard;

namespace Snippet;

internal class Pair<T>
{
    [global::System.Diagnostics.CodeAnalysis.AllowNull]
    public T First;
    [global::System.Diagnostics.CodeAnalysis.AllowNull]
    public T Second;

    public Pair(T first, T second)
    {
        this.First = first;
        this.Second = second;
    }

    public string Describe()
    {
        return $"Pair({(global::MistInvariant.Text(this.First))}, {(global::MistInvariant.Text(this.Second))})";
    }
}

internal class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Pair<int> intPair = new global::Snippet.Pair<int>(1, 2);
        global::Snippet.Pair<string> strPair = new global::Snippet.Pair<string>("hello", "world");
        global::System.Console.WriteLine(intPair.Describe());
        global::System.Console.WriteLine(strPair.Describe());
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
