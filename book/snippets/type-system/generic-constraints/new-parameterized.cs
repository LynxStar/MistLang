#nullable enable annotations
using Console = System.Console;
namespace Snippet;
internal class Program
{
    public static void Main()
    {
        Console.WriteLine(MistText.Format(((object)new IntFactory_Of_Snippet_Counter().Create(3).Value)));
    }
}

#nullable enable annotations
namespace Snippet;
internal class Counter
{
    public int Value;
    public Counter(int value)
    {
        this.Value = value;
    }
}

#nullable enable annotations
namespace Snippet;
internal class IntFactory_Of_Snippet_Counter
{
    public Counter Create(int value)
    {
        return new Counter(value);
    }
}
