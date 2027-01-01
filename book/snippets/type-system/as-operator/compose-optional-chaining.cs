#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Animal animal = ((Animal)new Dog("Rex", "Labrador"));
        Animal t2 = animal;
        Dog t3 = default(Dog);
        if ((((object)t2) is Dog))
        {
            t3 = ((Dog)((object)t2));
        }
        string breed = ((t3 is not null) ? t3.Breed : default(string));
        string b = default(string);
        {
            string t12 = breed;
            bool t13 = (t12 is not null);
            if (t13)
            {
                b = t12;
                Console.WriteLine(("Breed: " + b));
            }
        }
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
