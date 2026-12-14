using global::Standard;

namespace Snippet;

public class Animal : global::Standard.IClonable<global::Snippet.Animal>
{
    public int Legs;

    public Animal(int legs)
    {
        this.Legs = default(int);
        this.Legs = legs;
    }

    public virtual global::Snippet.Animal Clone()
    {
        var copy = (global::Snippet.Animal)MemberwiseClone();
        return copy;
    }
}

public class Dog : global::Snippet.Animal, global::Standard.IClonable<global::Snippet.Dog>
{
    public string Name;

    public Dog(int legs, string name) : base(legs)
    {
        this.Name = "";
        this.Name = name;
    }

    public override global::Snippet.Dog Clone()
    {
        var copy = (global::Snippet.Dog)base.Clone();
        return copy;
    }
}

public class SubclassCloneDemo
{
    public static void Main()
    {
        global::Snippet.Animal pet = new global::Snippet.Dog(4, "Rex");
        global::Snippet.Animal kept = pet.Clone();
        {
            if (kept is global::Snippet.Dog dog)
            {
                global::System.Console.WriteLine($"kept a Dog named {dog.Name}");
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
