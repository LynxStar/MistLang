using global::Standard;

namespace Snippet;

public class GenericBox<T>
{
    [global::System.Diagnostics.CodeAnalysis.AllowNull]
    public T value;

    public GenericBox(T v)
    {
        this.value = v;
    }

    public string Describe()
    {
        return $"Box({(global::MistInvariant.Text(this.value))})";
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.GenericBox<int> intBox = new global::Snippet.GenericBox<int>(42);
        global::Snippet.GenericBox<string> strBox = new global::Snippet.GenericBox<string>("Mist");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
