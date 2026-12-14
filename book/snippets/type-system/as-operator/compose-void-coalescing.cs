using global::Standard;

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

public class Dog : global::Snippet.Animal
{
    public string Breed;

    public Dog(string name, string breed) : base(name)
    {
        this.Breed = "";
        this.Breed = breed;
    }
}

public class Cat : global::Snippet.Animal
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
        global::Snippet.Animal animal = new global::Snippet.Cat("Luna", 7);
        global::Snippet.Dog dog = (animal as global::Snippet.Dog) ?? new global::Snippet.Dog("Default", "Unknown");
        global::System.Console.WriteLine($"{dog.Name}, {dog.Breed}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
