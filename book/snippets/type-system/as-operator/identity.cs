#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Dog dog = new Dog("Rex");
        Dog same = dog;
        Console.WriteLine(same.Name);
    }
}

#nullable enable annotations
namespace Snippet;
public class Dog
{
    public string Name;
    public Dog(string name)
    {
        this.Name = name;
    }
}
