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
        global::Snippet.Dog dog = new global::Snippet.Dog("Buddy", "Poodle");
        global::Snippet.Animal widened = ((global::Snippet.Animal)dog);
        global::System.Console.WriteLine(widened.Name);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
