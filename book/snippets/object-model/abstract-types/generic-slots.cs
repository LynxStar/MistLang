using global::Standard;

namespace Snippet;

public interface IShow
{
    string Show();
}

public class Card : global::Snippet.IShow
{
    public string Show()
    {
        return "card";
    }

    public Card()
    {
    }

    public static Card __CreateDefault()
    {
        return new Card();
    }
}

public interface IPicker
{
    string Pick<T>(T value)
        where T : global::Snippet.IShow;

    string Name<T>(T value)
        where T : global::Snippet.IShow;
}

public class Picker : global::Snippet.IPicker
{
    public string Pick<U>(U value)
        where U : global::Snippet.IShow
    {
        return value.Show();
    }

    public string Name<V>(V value)
    {
        return "any value";
    }

    public Picker()
    {
    }

    public static Picker __CreateDefault()
    {
        return new Picker();
    }

    string global::Snippet.IPicker.Name<T>(T value) => this.Name<T>(value);
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.IPicker picker = new global::Snippet.Picker();
        global::System.Console.WriteLine(picker.Pick<global::Snippet.Card>(new global::Snippet.Card()));
        global::System.Console.WriteLine(picker.Name<global::Snippet.Card>(new global::Snippet.Card()));
        global::System.Console.WriteLine(new global::Snippet.Picker().Name<int>(5));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
