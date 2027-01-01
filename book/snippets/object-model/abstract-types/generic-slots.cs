#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        IPicker picker = ((IPicker)new Picker());
        Console.WriteLine(picker.Pick(new Card()));
        Console.WriteLine(picker.Name(new Card()));
        Console.WriteLine(new Picker().Name(5));
    }
}

#nullable enable annotations
namespace Snippet;
public interface IShow
{
    public string Show();
}

#nullable enable annotations
namespace Snippet;
public class Card : IShow
{
    public string Show()
    {
        return "card";
    }
}

#nullable enable annotations
namespace Snippet;
public interface IPicker
{
    public string Pick(Card arg0);
    public string Name(Card arg0);
}

#nullable enable annotations
namespace Snippet;
public class Picker : IPicker
{
    public string Pick(Card value)
    {
        return value.Show();
    }
    public string Name(Card value)
    {
        return "any value";
    }
    public string Name(int value)
    {
        return "any value";
    }
}
