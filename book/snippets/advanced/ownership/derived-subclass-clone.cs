#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class SubclassCloneDemo
{
    public static void Main()
    {
        Animal pet = ((Animal)new Dog(4, "Rex"));
        Animal kept = pet.Clone();
        Dog dog = default(Dog);
        {
            Animal t3 = kept;
            bool t4 = (((object)t3) is Dog);
            if (t4)
            {
                dog = ((Dog)((object)t3));
                Console.WriteLine(("kept a Dog named " + dog.Name));
            }
        }
    }
}

#nullable enable annotations
namespace Snippet;
public class Animal
{
    public int Legs;
    public Animal(int legs)
    {
        this.Legs = legs;
    }
    public virtual Animal Clone()
    {
        return ((Animal)this.MemberwiseClone());
    }
}

#nullable enable annotations
namespace Snippet;
public class Dog : Animal
{
    public string Name;
    public Dog(int legs, string name) : base(legs)
    {
        this.Name = name;
    }
    public override Dog Clone()
    {
        return ((Dog)this.MemberwiseClone());
    }
}
