using Standard;

namespace Snippet;

public class Cat
{
    public string Name;

    public Cat(string name)
    {
        this.Name = "";
        this.Name = name;
    }
}

public class Tiger : Cat
{
    public Tiger(string name) : base(name)
    {
    }

    public Tiger Twin()
    {
        return new Tiger($"{this.Name} II");
    }
}

internal class Jaguar : Cat
{
    public Jaguar(string name) : base(name)
    {
    }

    public Jaguar Twin()
    {
        return new Jaguar($"{this.Name} II");
    }

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator Tiger?(Jaguar? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (Tiger)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Tiger));
        __Snippet_Cat_Name(copy) = __Snippet_Cat_Name(value);
        return copy;
    }

    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "Name")]
    private static extern ref string __Snippet_Cat_Name(Cat target);

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator Jaguar?(Tiger? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (Jaguar)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Jaguar));
        __Snippet_Cat_Name(copy) = __Snippet_Cat_Name(value);
        return copy;
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        Jaguar jaguar = new Jaguar("Bagheera");
        Jaguar twin = jaguar.Twin();
        Cat cat = twin;
        object boxed = twin;
        System.Console.WriteLine($"twin={twin.Name} cat={cat.Name}");
        System.Console.WriteLine($"is Jaguar={boxed is Jaguar} is Tiger={boxed is Tiger} is Cat={boxed is Cat}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
