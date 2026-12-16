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

public class Program
{
    public static void Main(string[] args)
    {
        Dog dog = new Dog("Buddy", "Poodle");
        Animal widened = ((Animal)dog);
        System.Console.WriteLine(widened.Name);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
