using Standard;

namespace Snippet;

public interface IShow
{
    string Show();
}

public class Card : IShow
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
        where T : IShow;

    string Name<T>(T value)
        where T : IShow;
}

public class Picker : IPicker
{
    public string Pick<U>(U value)
        where U : IShow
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

    string IPicker.Name<T>(T value) => this.Name<T>(value);
}

public class Program
{
    public static void Main(string[] args)
    {
        IPicker picker = new Picker();
        System.Console.WriteLine(picker.Pick<Card>(new Card()));
        System.Console.WriteLine(picker.Name<Card>(new Card()));
        System.Console.WriteLine(new Picker().Name<int>(5));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
