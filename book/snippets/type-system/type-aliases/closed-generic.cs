using Standard;

namespace Snippet;

public class GenericBox<T>
{
    [System.Diagnostics.CodeAnalysis.AllowNull]
    public T value;

    public GenericBox(T v)
    {
        MistǀReceiver<T>.Rebind(ref this.value, v);
    }

    public string Describe()
    {
        return $"Box({MistInvariant.Text(this.value)})";
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        GenericBox<int> intBox = new GenericBox<int>(42);
        GenericBox<string> strBox = new GenericBox<string>("Mist");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
