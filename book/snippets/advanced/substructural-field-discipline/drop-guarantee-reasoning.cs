using Standard;

namespace Snippets;

public class AffineToken
{
    private int Id;

    public AffineToken(int id)
    {
        this.Id = default(int);
        this.Id = id;
    }

    public void Drop()
    {
        System.Console.WriteLine(System.FormattableString.Invariant($"AffineToken({this.Id}).Drop()"));
    }
}

public class Counter
{
    private int Value;

    public Counter(int v)
    {
        this.Value = default(int);
        this.Value = v;
    }
}

public class AffineContainer
{
    private Snippets.AffineToken Inner;
    private Snippets.Counter Uses;
    private int Id;

    public AffineContainer(int id)
    {
        this.Id = default(int);
        this.Inner = new Snippets.AffineToken(id);
        this.Uses = new Snippets.Counter(0);
        this.Id = id;
    }

    public void Drop()
    {
        try
        {
            System.Console.WriteLine("AffineContainer.Drop()");
        }
        finally
        {
            this.Inner.Drop();
        }
    }
}

public class Program
{
    public static void Main()
    {
        {
            var __e1309 = new Snippets.AffineContainer(1);
            MistContext.Push<Snippets.AffineContainer>(__e1309);
            try
            {
                System.Console.WriteLine("Inside with block — container will be dropped");
            }
            finally
            {
                MistContext.Pop<Snippets.AffineContainer>();
                __e1309.Drop();
            }
        }
        System.Console.WriteLine("Done");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
