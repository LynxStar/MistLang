using global::Standard;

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
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"AffineToken({this.Id}).Drop()"));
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
    private global::Snippets.AffineToken Inner;
    private global::Snippets.Counter Uses;
    private int Id;

    public AffineContainer(int id)
    {
        this.Id = default(int);
        this.Inner = new global::Snippets.AffineToken(id);
        this.Uses = new global::Snippets.Counter(0);
        this.Id = id;
    }

    public void Drop()
    {
        try
        {
            global::System.Console.WriteLine("AffineContainer.Drop()");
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
            var __e1 = new global::Snippets.AffineContainer(1);
            global::MistContext.Push<global::Snippets.AffineContainer>(__e1);
            try
            {
                global::System.Console.WriteLine("Inside with block — container will be dropped");
            }
            finally
            {
                global::MistContext.Pop<global::Snippets.AffineContainer>();
                __e1.Drop();
            }
        }
        global::System.Console.WriteLine("Done");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
