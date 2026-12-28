#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Dog dog = new Dog("Buddy", "Poodle");
        Animal widened = ((Animal)dog);
        Console.WriteLine(widened.Name);
    }
}

#nullable enable annotations
namespace Snippet;
public class Animal
{
    public string Name;
    public Animal(string name)
    {
        this.Name = name;
    }
}

#nullable enable annotations
namespace Snippet;
public class Dog : Animal
{
    public string Breed;
    public Dog(string name, string breed) : base(name)
    {
        this.Breed = breed;
    }
}
