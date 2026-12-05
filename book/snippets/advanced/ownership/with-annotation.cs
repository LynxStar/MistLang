using Standard;

namespace Snippet;

public class Resource
{
    public int Id;
    public int Priority;

    public Resource(int id, int priority)
    {
        this.Id = default(int);
        this.Priority = default(int);
        this.Id = id;
        this.Priority = priority;
    }

    public int PeekId()
    {
        return this.Id;
    }

    public void Upgrade()
    {
        this.Priority = this.Priority + 1;
    }

    public int Retire()
    {
        return this.Priority;
    }
}

public class WithAnnotationDemo
{
    public static void Main()
    {
        Snippet.Resource res = new Snippet.Resource(42, 1);
        System.Console.WriteLine(System.FormattableString.Invariant($"peek={res.PeekId()}"));
        res.Upgrade();
        System.Console.WriteLine(System.FormattableString.Invariant($"retired at priority {res.Retire()}"));
    }

    public WithAnnotationDemo()
    {
    }

    public static WithAnnotationDemo __CreateDefault()
    {
        return new WithAnnotationDemo();
    }
}
