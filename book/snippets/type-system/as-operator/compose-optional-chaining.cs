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

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Animal animal = new global::Snippet.Dog("Rex", "Labrador");
        string? breed = (animal as global::Snippet.Dog)?.Breed;
        {
            if (breed is string b)
            {
                global::System.Console.WriteLine($"Breed: {b}");
            }
        }
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
