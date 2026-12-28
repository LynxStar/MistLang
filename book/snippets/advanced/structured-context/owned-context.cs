#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static int Read()
    {
        Counter count = MistContext.slot0.Value;
        return count.Value;
    }
    public static void Bump()
    {
        Counter count = MistContext.slot0.Value;
        count.Value = (count.Value + 1);
    }
    public static void Main()
    {
        Counter counter = new Counter(1);
        {
            Counter installed = counter;
            Counter t1 = MistContext.slot0.Value;
            MistContext.slot0.Value = installed;
            try
            {
                Console.WriteLine(MistText.Format(((object)Program.Read())));
                Program.Bump();
                Console.WriteLine(MistText.Format(((object)Program.Read())));
            }
            finally
            {
                MistContext.slot0.Value = t1;
            }
        }
        Console.WriteLine(MistText.Format(((object)counter.Value)));
    }
}

#nullable enable annotations
namespace Snippet;
public class Counter
{
    public int Value;
    public Counter(int start)
    {
        this.Value = start;
    }
}
