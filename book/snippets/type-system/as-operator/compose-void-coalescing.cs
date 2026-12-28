#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Animal animal = ((Animal)new Cat("Luna", 7));
        Animal t2 = animal;
        Dog t3 = default(Dog);
        if ((((object)t2) is Dog))
        {
            t3 = ((Dog)((object)t2));
        }
        Dog t7;
        if ((t3 is not null))
        {
            t7 = t3;
        }
        else
        {
            t7 = new Dog("Default", "Unknown");
        }
        Dog dog = t7;
        string t11 = dog.Name;
        string t12 = dog.Breed;
        Console.WriteLine(((t11 + ", ") + t12));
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

#nullable enable annotations
namespace Snippet;
public class Cat : Animal
{
    public int Lives;
    public Cat(string name, int lives) : base(name)
    {
        this.Lives = lives;
    }
}
