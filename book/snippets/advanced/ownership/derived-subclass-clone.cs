using Standard;

namespace Snippet;

public class Animal : IClonable<Animal>
{
    public int Legs;

    public Animal(int legs)
    {
        this.Legs = default(int);
        this.Legs = legs;
    }

    public virtual Animal Clone()
    {
        var copy = (Animal)MemberwiseClone();
        return copy;
    }
}

public class Dog : Animal, IClonable<Dog>
{
    public string Name;

    public Dog(int legs, string name) : base(legs)
    {
        this.Name = "";
        this.Name = name;
    }

    public override Dog Clone()
    {
        var copy = (Dog)base.Clone();
        return copy;
    }
}

public class SubclassCloneDemo
{
    public static void Main()
    {
        Animal pet = new Dog(4, "Rex");
        Animal kept = pet.Clone();
        {
            if (kept is Dog dog)
            {
                System.Console.WriteLine($"kept a Dog named {dog.Name}");
            }
        }
    }

    public SubclassCloneDemo()
    {
    }

    public static SubclassCloneDemo __CreateDefault()
    {
        return new SubclassCloneDemo();
    }
}
