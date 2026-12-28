#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    private static void PrintDescription(IDescribable item)
    {
        Console.WriteLine(item.Describe());
    }
    public static void Main(string[] args)
    {
        Person person = new Person("Alice", 30);
        Robot robot = new Robot("T-800", 2);
        IDescribable describable = ((IDescribable)person);
        Program.PrintDescription(((IDescribable)person));
        Program.PrintDescription(((IDescribable)robot));
    }
}

#nullable enable annotations
namespace Snippet;
public class Person : IDescribable
{
    private string name;
    private int age;
    public Person(string name, int age)
    {
        this.name = name;
        this.age = age;
    }
    public string Describe()
    {
        string t1 = this.name;
        string t3 = MistText.Format(this.age);
        return ((("Person: " + t1) + ", age ") + t3);
    }
}
