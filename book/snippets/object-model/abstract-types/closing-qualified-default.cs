#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Half half = new Half();
        ISized_Of_Int32_1 one = ((ISized_Of_Int32_1)half);
        ISized_Of_Int32_2 two = ((ISized_Of_Int32_2)half);
        string t3 = MistText.Format(one.Size());
        string t6 = MistText.Format(two.Size());
        Console.WriteLine(((t3 + ", ") + t6));
        Single single = new Single();
        Console.WriteLine(MistText.Format(((object)single.Size())));
    }
}

#nullable enable annotations
namespace Snippet;
public class Half : ISized_Of_Int32_1, ISized_Of_Int32_2
{
    public int Size()
    {
        int t1 = unchecked(2 * 10);
        return t1;
    }
    internal int Size__1()
    {
        return 17;
    }
    int ISized_Of_Int32_1.Size()
    {
        return this.Size__1();
    }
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

#nullable enable annotations
namespace Snippet;
public class Single : ISized_Of_Int32_4
{
    internal int Size()
    {
        return 41;
    }
    int ISized_Of_Int32_4.Size()
    {
        return this.Size();
    }
}

#nullable enable annotations
namespace Snippet;
public interface ISized_Of_Int32_4
{
    public int Size();
}
