#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Animal animal = ((Animal)new Dog("Fido", "Beagle"));
        Animal t2 = animal;
        Dog t3 = default(Dog);
        if ((((object)t2) is Dog))
        {
            t3 = ((Dog)((object)t2));
        }
        Dog maybeDog = t3;
        Dog d = default(Dog);
        {
            Dog t7 = maybeDog;
            bool t8 = (t7 is not null);
            if (t8)
            {
                d = t7;
                Console.WriteLine(("Got a dog: " + d.Breed));
            }
            else
            {
                Console.WriteLine("Not a dog");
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
