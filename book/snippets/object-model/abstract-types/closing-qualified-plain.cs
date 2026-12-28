#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Mixed mixed = new Mixed();
        INamed_Of_Int32 ints = ((INamed_Of_Int32)mixed);
        INamed_Of_String strings = ((INamed_Of_String)mixed);
        string t2 = mixed.Name();
        string t4 = ints.Name();
        string t6 = strings.Name();
        Console.WriteLine(((((t2 + ", ") + t4) + ", ") + t6));
    }
}

#nullable enable annotations
namespace Snippet;
public class Mixed : INamed_Of_Int32, INamed_Of_String
{
    public string Name()
    {
        return "plain";
    }
    internal string Name__1()
    {
        return "qualified for int";
    }
    string INamed_Of_Int32.Name()
    {
        return this.Name__1();
    }
}

#nullable enable annotations
namespace Snippet;
public interface INamed_Of_Int32
{
    public string Name();
}

#nullable enable annotations
namespace Snippet;
public interface INamed_Of_String
{
    public string Name();
}
