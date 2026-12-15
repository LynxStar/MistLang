using Standard;

namespace Snippet;

public class Person : IDescribable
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
        return System.FormattableString.Invariant($"Person: {this.name}, age {this.age}");
    }
}

public class Program
{
    private static void PrintDescription(IDescribable item)
    {
        System.Console.WriteLine(item.Describe());
    }

    public static void Main(string[] args)
    {
        Person person = new Person("Alice", 30);
        Robot robot = new Robot("T-800", 2);
        IDescribable describable = person;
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
