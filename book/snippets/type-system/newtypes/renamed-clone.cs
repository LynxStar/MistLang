#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Jaguar jaguar = new Jaguar("Bagheera");
        Jaguar twin = jaguar.Twin();
        Cat cat = ((Cat)twin);
        object boxed = ((object)twin);
        string t2 = twin.Name;
        string t3 = cat.Name;
        Console.WriteLine(((("twin=" + t2) + " cat=") + t3));
        string t9 = MistText.Format((((object)boxed) is Jaguar));
        string t12 = MistText.Format((((object)boxed) is Tiger));
        string t15 = MistText.Format((((object)boxed) is Cat));
        Console.WriteLine(((((("is Jaguar=" + t9) + " is Tiger=") + t12) + " is Cat=") + t15));
    }
}

#nullable enable annotations
namespace Snippet;
public class Cat
{
    public string Name;
    public Cat(string name)
    {
        this.Name = name;
    }
    internal Cat(System.ValueTuple arg0, string arg1)
    {
        this.Name = arg1;
    }
}

#nullable enable annotations
namespace Snippet;
public class Tiger : Cat
{
    public Tiger(string name) : base(name)
    {
    }
    public Tiger Twin()
    {
        return new Tiger((this.Name + " II"));
    }
    internal Tiger(System.ValueTuple arg0, string arg1) : base(default(System.ValueTuple), arg1)
    {
    }
}

#nullable enable annotations
namespace Snippet;
internal class Jaguar : Cat
{
    public Jaguar(string name) : base(name)
    {
    }
    public Jaguar Twin()
    {
        return new Jaguar((this.Name + " II"));
    }
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator Tiger?(Jaguar? value)
    {
        if ((value is null))
        {
            return default(Tiger);
        }
        return new Tiger(default(System.ValueTuple), value.Name);
    }
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator Jaguar?(Tiger? value)
    {
        if ((value is null))
        {
            return default(Jaguar);
        }
        return new Jaguar(default(System.ValueTuple), value.Name);
    }
    internal Jaguar(System.ValueTuple arg0, string arg1) : base(default(System.ValueTuple), arg1)
    {
    }
}
