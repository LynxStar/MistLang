using global::Standard;

namespace Snippet;

public class Person : global::Snippet.IDescribable
{
    private string name;
    private int age;

    public Person(string name, int age)
    {
        this.name = "";
        this.age = default(int);
        this.name = name;
        this.age = age;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Person: {this.name}, age {this.age}");
    }
}

public class Program
{
    private static void PrintDescription(global::Snippet.IDescribable item)
    {
        global::System.Console.WriteLine(item.Describe());
    }

    public static void Main(string[] args)
    {
        global::Snippet.Person person = new global::Snippet.Person("Alice", 30);
        global::Snippet.Robot robot = new global::Snippet.Robot("T-800", 2);
        global::Snippet.IDescribable describable = person;
        PrintDescription(person);
        PrintDescription(robot);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
