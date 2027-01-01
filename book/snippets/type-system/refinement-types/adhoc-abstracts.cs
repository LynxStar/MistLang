#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        IStrictProcessor weaker = ((IStrictProcessor)new WeakerProcessor());
        IStrictProcessor t2 = weaker;
        int t3 = ((int)50);
        Console.WriteLine(t2.Process(t3));
        IStrictProcessor lenient = ((IStrictProcessor)new LenientProcessor());
        IStrictProcessor t6 = lenient;
        int t7 = ((int)50);
        Console.WriteLine(t6.Process(t7));
    }
}

#nullable enable annotations
namespace Snippet;
public interface IStrictProcessor
{
    public string Process(int arg0);
}

#nullable enable annotations
namespace Snippet;
internal class WeakerProcessor : IStrictProcessor
{
    public string Process(int x)
    {
        return (("WeakerProcessor.Process(" + MistText.Format(x)) + ") accepted (weaker constraint >= 0)");
    }
}

#nullable enable annotations
namespace Snippet;
internal class LenientProcessor : IStrictProcessor
{
    public string Process(int x)
    {
        return (("LenientProcessor.Process(" + MistText.Format(x)) + ") accepted (no constraint)");
    }
}
