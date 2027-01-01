#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class WithAnnotationDemo
{
    public static void Main()
    {
        Resource res = new Resource(42, 1);
        Console.WriteLine(("peek=" + MistText.Format(res.PeekId())));
        res.Upgrade();
        Console.WriteLine(("retired at priority " + MistText.Format(res.Retire())));
    }
}

#nullable enable annotations
namespace Snippet;
public class Resource
{
    public int Id;
    public int Priority;
    public Resource(int id, int priority)
    {
        this.Id = id;
        this.Priority = priority;
    }
    public int PeekId()
    {
        return this.Id;
    }
    public void Upgrade()
    {
        int t2 = (this.Priority + 1);
        this.Priority = t2;
    }
    public int Retire()
    {
        return this.Priority;
    }
}
