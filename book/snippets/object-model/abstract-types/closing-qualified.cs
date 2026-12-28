#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Both both = new Both();
        INamed_Of_Int32 ints = ((INamed_Of_Int32)both);
        INamed_Of_String strings = ((INamed_Of_String)both);
        ISized_Of_Int32_1 one = ((ISized_Of_Int32_1)both);
        ISized_Of_Int32_2 two = ((ISized_Of_Int32_2)both);
        string t2 = ints.Name();
        string t4 = strings.Name();
        Console.WriteLine(((t2 + ", ") + t4));
        string t9 = MistText.Format(one.Size());
        string t12 = MistText.Format(two.Size());
        Console.WriteLine(((t9 + ", ") + t12));
    }
}

#nullable enable annotations
namespace Snippet;
public class Both : INamed_Of_Int32, INamed_Of_String, ISized_Of_Int32_1, ISized_Of_Int32_2
{
    internal string Name()
    {
        return "for int";
    }
    internal string Name__1()
    {
        return "for string";
    }
    internal int Size()
    {
        return 17;
    }
    internal int Size__1()
    {
        return 5000;
    }
    string INamed_Of_Int32.Name()
    {
        return this.Name();
    }
    string INamed_Of_String.Name()
    {
        return this.Name__1();
    }
    int ISized_Of_Int32_1.Size()
    {
        return this.Size();
    }
    int ISized_Of_Int32_2.Size()
    {
        return this.Size__1();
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

#nullable enable annotations
namespace Snippet;
public interface ISized_Of_Int32_1
{
    public int Size();
}

#nullable enable annotations
namespace Snippet;
public interface ISized_Of_Int32_2
{
    public int Size();
}
