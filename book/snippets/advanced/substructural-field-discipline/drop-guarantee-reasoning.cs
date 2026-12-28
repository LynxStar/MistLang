#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Program
{
    public static void Main()
    {
        {
            AffineContainer installed = new AffineContainer(1);
            try
            {
                AffineContainer t1 = MistContext.slot0.Value;
                MistContext.slot0.Value = installed;
                try
                {
                    Console.WriteLine("Inside with block — container will be dropped");
                }
                finally
                {
                    MistContext.slot0.Value = t1;
                }
            }
            finally
            {
                installed.Drop();
            }
        }
        Console.WriteLine("Done");
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class AffineToken
{
    private int Id;
    public AffineToken(int id)
    {
        this.Id = id;
    }
    public void Drop()
    {
        Console.WriteLine((("AffineToken(" + MistText.Format(this.Id)) + ").Drop()"));
    }
}

#nullable enable annotations
namespace Snippets;
public class Counter
{
    private int Value;
    public Counter(int v)
    {
        this.Value = v;
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class AffineContainer
{
    private AffineToken Inner;
    private Counter Uses;
    private int Id;
    public AffineContainer(int id)
    {
        AffineToken t2 = new AffineToken(id);
        this.Inner = t2;
        Counter t3 = new Counter(0);
        this.Uses = t3;
        this.Id = id;
    }
    public void Drop()
    {
        try
        {
            Console.WriteLine("AffineContainer.Drop()");
        }
        finally
        {
            AffineToken t1 = this.Inner;
            t1.Drop();
        }
    }
}
