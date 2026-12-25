using Standard;

namespace Snippet;

public class Animal
{
    public string Name;

    public Animal(string name)
    {
        this.Name = "";
        this.Name = name;
    }
}

public class Dog : Animal
{
    public string Breed;

    public Dog(string name, string breed) : base(name)
    {
        this.Breed = "";
        this.Breed = breed;
    }
}

public class Cat : Animal
{
    public int Lives;

    public Cat(string name, int lives) : base(name)
    {
        this.Lives = default(int);
        this.Lives = lives;
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        Animal animal = new Cat("Luna", 7);
        Dog dog = (animal as Dog) ?? new Dog("Default", "Unknown");
        System.Console.WriteLine($"{dog.Name}, {dog.Breed}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
