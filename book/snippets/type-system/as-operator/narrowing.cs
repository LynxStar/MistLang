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
        global::Snippet.Animal animal = new global::Snippet.Dog("Fido", "Beagle");
        global::Snippet.Dog? maybeDog = (animal as global::Snippet.Dog);
        {
            if (maybeDog is global::Snippet.Dog d)
            {
                global::System.Console.WriteLine($"Got a dog: {d.Breed}");
            }
            else
            {
                global::System.Console.WriteLine("Not a dog");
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
