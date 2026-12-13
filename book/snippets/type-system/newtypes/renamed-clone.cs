using global::Standard;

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

public class Tiger : global::Snippet.Cat
{
    public Tiger(string name) : base(name)
    {
    }

    public global::Snippet.Tiger Twin()
    {
        return new global::Snippet.Tiger($"{this.Name} II");
    }
}

internal class Jaguar : global::Snippet.Cat
{
    public Jaguar(string name) : base(name)
    {
    }

    public global::Snippet.Jaguar Twin()
    {
        return new global::Snippet.Jaguar($"{this.Name} II");
    }

    [return: global::System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator global::Snippet.Tiger?(global::Snippet.Jaguar? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (global::Snippet.Tiger)global::System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(global::Snippet.Tiger));
        __Snippet_Cat_Name(copy) = __Snippet_Cat_Name(value);
        return copy;
    }

    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "Name")]
    private static extern ref string __Snippet_Cat_Name(global::Snippet.Cat target);

    [return: global::System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator global::Snippet.Jaguar?(global::Snippet.Tiger? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (global::Snippet.Jaguar)global::System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(global::Snippet.Jaguar));
        __Snippet_Cat_Name(copy) = __Snippet_Cat_Name(value);
        return copy;
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Jaguar jaguar = new global::Snippet.Jaguar("Bagheera");
        global::Snippet.Jaguar twin = jaguar.Twin();
        global::Snippet.Cat cat = twin;
        object boxed = twin;
        global::System.Console.WriteLine($"twin={twin.Name} cat={cat.Name}");
        global::System.Console.WriteLine($"is Jaguar={(boxed is global::Snippet.Jaguar)} is Tiger={(boxed is global::Snippet.Tiger)} is Cat={(boxed is global::Snippet.Cat)}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
