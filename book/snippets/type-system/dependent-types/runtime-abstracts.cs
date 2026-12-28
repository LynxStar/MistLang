#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static int Use(ISized_Of_Int32_2 s)
    {
        int t1 = 2;
        return t1;
    }
    public static void Main()
    {
        ISized_Of_Int32_2 two = ((ISized_Of_Int32_2)new Both());
        ISized_Of_Int32_2 b = ((ISized_Of_Int32_2)new Both());
        string t3 = MistText.Format(2);
        string t4 = MistText.Format(2);
        Console.WriteLine(((("two.N = " + t3) + ", b.N = ") + t4));
        int t8 = 2;
        Console.WriteLine(("Use(b) = " + MistText.Format(Program.Use(b))));
        object o = ((object)new Both());
        ISized_Of_Int32_1 one = default(ISized_Of_Int32_1);
        {
            object t14 = o;
            bool t15 = (((object)t14) is ISized_Of_Int32_1);
            if (t15)
            {
                one = ((ISized_Of_Int32_1)((object)t14));
                Console.WriteLine(("as ISized<1>: " + MistText.Format(1)));
            }
        }
        object t19 = o;
        bool fitsBoth = ((((object)t19) is ISized_Of_Runtime_Int32) && (((ISized_Of_Runtime_Int32)((object)t19)).Read_N() >= 0));
        Console.WriteLine(("is ISized<ZeroOrPositiveInt>: " + MistText.Format(fitsBoth)));
    }
}

#nullable enable annotations
namespace Snippet;
public class Both : ISized_Of_Int32_1, ISized_Of_Int32_2
{
    public string Describe()
    {
        return "both";
    }
}

#nullable enable annotations
namespace Snippet;
public interface ISized_Of_Int32_1
{
    public string Describe();
}

#nullable enable annotations
namespace Snippet;
public interface ISized_Of_Int32_2
{
    public string Describe();
}

#nullable enable annotations
namespace Snippet;
public interface ISized_Of_Runtime_Int32
{
    public string Describe();
    public int Read_N();
}
